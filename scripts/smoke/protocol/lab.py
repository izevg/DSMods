import argparse
import hashlib
import hmac
import json
import logging
import os
import platform
import signal
import stat
import subprocess
import sys
import tempfile
import uuid
from pathlib import Path

from .evidence import Evidence, validate
from .profiles import PINS, load_profile

LIMITS = {"boot": 120, "verify": 260}
STARTUP_ALLOWANCE = 60
SHUTDOWN_ALLOWANCE = 30
DISK_CONFIG = """[Logging]
UnityLogListening = true

[Logging.Disk]
Enabled = true
AppendLog = false
WriteUnityLog = true
LogLevels = Fatal, Error, Warning, Message, Info
"""
ROOT = Path(__file__).resolve().parents[3]
X11_SOCKET_DIR = Path("/tmp/.X11-unix")


class RunFailure(Exception):
    pass


def group_exists(pid):
    try:
        os.killpg(pid, 0)
    except ProcessLookupError:
        return False
    return True


def stop_group(pid, signum):
    try:
        os.killpg(pid, signum)
    except ProcessLookupError:
        return


def terminate(process, grace):
    stop_group(process.pid, signal.SIGTERM)
    try:
        process.wait(grace)
    except subprocess.TimeoutExpired as error:
        logging.getLogger(__name__).debug(
            "Process group %d exceeded its %s-second SIGTERM grace period",
            process.pid, error.timeout,
        )
    finally:
        stop_group(process.pid, signal.SIGKILL)
        process.wait()


def run_process(command, *, cwd, env, output, timeout, grace=5):
    with subprocess.Popen(command, cwd=cwd, env=env, stdout=output,
                          stderr=subprocess.STDOUT, start_new_session=True) as process:
        try:
            status = process.wait(timeout=timeout)
            if group_exists(process.pid):
                raise RunFailure("launcher exited while its process group was still active")
        except BaseException:
            terminate(process, grace)
            raise
    if status != 0:
        raise RunFailure(f"process exit status {status}")


def closed_directory(path):
    absolute = Path(os.path.abspath(path))
    physical = absolute.resolve(strict=True)
    if not absolute.is_dir() or absolute != physical:
        raise ValueError("lab directories must be physical, with no symlink ancestors")
    if "steamapps" in {part.lower() for part in absolute.parts} or absolute == ROOT:
        raise ValueError("an active installation or checkout cannot serve as a lab")
    return absolute


def require_regular(path):
    info = path.lstat()
    if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1:
        raise ValueError(f"linked or non-regular lab file: {path}")
    return path


def check_tree(root):
    for path in root.rglob("*"):
        if path.is_symlink() or not path.is_dir():
            require_regular(path)


def token_matches(arm_file, token):
    with require_regular(arm_file).open("rb") as stream:
        expected = stream.read(129).removesuffix(b"\n")
    actual = token.encode("utf-8")
    return 16 <= len(actual) <= 128 and hmac.compare_digest(actual, expected)


def arm(game, prefix, token):
    if game.is_relative_to(prefix) or prefix.is_relative_to(game):
        raise ValueError("game copy and prefix must be disjoint")
    arm_file = prefix / ".dojinshi-smoke-arm"
    if set(prefix.iterdir()) != {arm_file} or not token_matches(arm_file, token):
        raise ValueError("fresh prefix and matching one-time arm token required")
    check_tree(game)
    if any((game / "BepInEx").glob("LogOutput.log*")):
        raise ValueError("game copy already contains log evidence")
    with (prefix / ".dojinshi-smoke-used").open("x", encoding="ascii"):
        arm_file.unlink()


def wine_path(path):
    return "Z:" + str(path).replace("/", "\\")


def proton_command():
    root = Path(os.environ["DOJINSHI_LAB_PROTON"]).resolve(strict=True)
    launcher = root / "proton"
    if launcher.exists():
        command = [launcher, "run"]
    else:
        wine = root / "files/bin/wine64"
        command = [wine if wine.is_file() else root / "files/bin/wine"]
    server = root / "files/bin/wineserver"
    if not all(path.is_file() and os.access(path, os.X_OK) for path in (command[0], server)):
        raise ValueError("DOJINSHI_LAB_PROTON must identify an installed Proton distribution")
    return command, server


def display_socket(directory, pattern):
    return next((path for path in sorted(directory.glob(pattern))
                 if path.is_socket() and path.suffix != ".lock"), None)


def desktop_environment(env):
    if not env.get("DISPLAY"):
        socket = display_socket(X11_SOCKET_DIR, "X[0-9]*")
        if socket is not None:
            env["DISPLAY"] = ":" + socket.name[1:]
    host_runtime = os.environ.get("XDG_RUNTIME_DIR")
    if host_runtime:
        # An absolute socket path keeps Wayland usable with the lab's private runtime directory.
        display = env.get("WAYLAND_DISPLAY")
        directory = Path(host_runtime)
        socket = directory / display if display else display_socket(directory, "wayland-*")
        if socket is not None:
            env["WAYLAND_DISPLAY"] = str(socket)


def isolated_environment(prefix, server):
    keys = ("PATH", "HOME", "DISPLAY", "WAYLAND_DISPLAY", "XAUTHORITY", "LANG", "LC_ALL")
    env = {key: os.environ[key] for key in keys if key in os.environ}
    desktop_environment(env)
    env.setdefault("HOME", str(prefix))
    steam_client = os.environ.get("STEAM_COMPAT_CLIENT_INSTALL_PATH")
    if not steam_client:
        steam_client = prefix / "steam-client"
        steam_client.mkdir(mode=0o700)
    runtime = prefix / "runtime"
    runtime.mkdir(mode=0o700)
    env.update(STEAM_COMPAT_DATA_PATH=str(prefix), STEAM_COMPAT_CLIENT_INSTALL_PATH=str(steam_client),
               WINEPREFIX=str(prefix / "pfx"), WINEDLLOVERRIDES="winhttp=n,b", WINESERVER=str(server),
               XDG_CONFIG_HOME=str(prefix / "config"), XDG_DATA_HOME=str(prefix / "data"),
               XDG_CACHE_HOME=str(prefix / "cache"), XDG_RUNTIME_DIR=str(runtime))
    return env


def write_receipt(game, prefix, profile, digest, run_id):
    binaries = sorted((game / "BepInEx/plugins").rglob("*.dll"))
    archives = sorted(game.glob("*.zip"))
    receipt = {
        "profileId": profile["profileId"], "profileSha256": digest, "runId": run_id,
        "host": platform.platform(),
        "commit": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
        "sha256": {str(path.relative_to(game)): hashlib.sha256(path.read_bytes()).hexdigest()
                   for path in [game / "DoujinShopSimulator.exe", *binaries]},
        "archiveSha256": {path.name: hashlib.sha256(require_regular(path).read_bytes()).hexdigest()
                          for path in archives},
    }
    (prefix / "receipt.json").write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")


def launch(game, prefix, command, server, arguments, probe_timeout):
    # The in-game probe starts its own deadline when it arms.
    timeout = STARTUP_ALLOWANCE + probe_timeout + SHUTDOWN_ALLOWANCE
    env = isolated_environment(prefix, server)
    with (prefix / "process.log").open("xb") as output:
        try:
            run_process([*command, game / "DoujinShopSimulator.exe", *arguments],
                        cwd=game, env=env, output=output, timeout=timeout)
            run_process([server, "-w"], cwd=game, env=env, output=output, timeout=10)
        except BaseException:
            run_process([server, "-k"], cwd=game, env=env, output=output, timeout=10)
            raise


def qualify(args):
    profile, digest = load_profile(args.profile)
    game, prefix = map(closed_directory, (args.game_copy, args.prefix))
    command, server = proton_command()
    require_regular(game / "DoujinShopSimulator.exe")
    arm(game, prefix, args.arm_token)
    mode = profile["mode"]
    run_id = uuid.uuid4().hex
    config = game / "BepInEx/config/BepInEx.cfg"
    config.parent.mkdir(exist_ok=True)
    config.write_text(DISK_CONFIG, encoding="ascii")
    write_receipt(game, prefix, profile, digest, run_id)
    with tempfile.TemporaryDirectory(prefix="dojinshi-smoke-save.", dir="/tmp") as directory:
        save = Path(directory)
        (save / ".dojinshi-smoke-disposable").touch()
        arguments = ["-hsNoSteam", "-hsMute", "-hsModSmoke" if mode == "boot" else "-hsModVerify",
                     "-hsModSaveDir", wine_path(save), "-hsModRunId", run_id,
                     "-hsModProfile", f"{args.profile}:{digest}"]
        launch(game, prefix, command, server, arguments, LIMITS[mode])
    log = require_regular(game / "BepInEx/LogOutput.log")
    if any(log.parent.glob("LogOutput.log.*")):
        raise RunFailure("BepInEx wrote to a fallback log")
    with log.open("rb") as stream:
        failure = validate(stream, Evidence(profile, digest, run_id))
    if failure:
        raise RunFailure(failure)
    print(f"SMOKE PASS: {run_id} {log}")


def main(argv=None):
    parser = argparse.ArgumentParser(description="Operator-armed isolated Proton qualification")
    parser.add_argument("--game-copy", type=Path, required=True)
    parser.add_argument("--prefix", type=Path, required=True)
    parser.add_argument("--profile", choices=PINS, required=True)
    parser.add_argument("--arm-token", required=True)
    args = parser.parse_args(argv)
    try:
        qualify(args)
    except (RunFailure, subprocess.TimeoutExpired) as error:
        print(f"SMOKE FAIL: {error}", file=sys.stderr)
        return 1
    except (OSError, ValueError, KeyError, subprocess.CalledProcessError) as error:
        print(f"SMOKE OPERATOR LOCK: {error}", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())

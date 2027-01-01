import os
import socket
import subprocess
import sys
import tempfile
from pathlib import Path
from unittest.mock import Mock, patch

from .log_cases import RUN_ID, encode, make_records
from protocol import lab
from protocol.lab import RunFailure, run_process
from protocol.profiles import load_profile

WRAPPER = lab.ROOT / "scripts/smoke-test.sh"


def fake_process(code, path, timeout=2.0):
    with tempfile.TemporaryFile() as output:
        run_process([sys.executable, "-B", "-c", code, str(path)],
                    cwd=path.parent, env=None, output=output, timeout=timeout, grace=0.2)


def delayed_arm_and_cleanup(root):
    wine, server = Path("fake-game"), Path("fake-server")
    startup, probe, shutdown = 2, 5, 3
    arm_at = startup
    complete_at = arm_at + probe - 1
    exit_at = complete_at + shutdown
    game_process = Mock()
    server_process = Mock()

    def wait_for_game(timeout):
        if timeout < exit_at:
            raise subprocess.TimeoutExpired(wine, timeout)
        return 0

    game_process.wait.side_effect = wait_for_game
    server_process.wait.return_value = 0
    with (
        patch.object(lab, "STARTUP_ALLOWANCE", startup),
        patch.object(lab, "SHUTDOWN_ALLOWANCE", shutdown),
        patch.object(lab, "group_exists", return_value=False),
        patch.object(lab, "terminate") as terminate,
        patch.object(lab.subprocess, "Popen") as popen,
    ):
        popen.return_value.__enter__.side_effect = [game_process, server_process]
        lab.launch(root, root, [wine], server, [], probe)
    game_process.wait.assert_called_once_with(timeout=startup + probe + shutdown)
    server_process.wait.assert_called_once_with(timeout=10)
    assert popen.call_args_list[1].args[0] == [server, "-w"]
    terminate.assert_not_called()


def fake_binary(path, code):
    path.write_text("#!/usr/bin/env python3\n" + code, encoding="utf-8")
    path.chmod(0o700)


def relative_launcher_paths(root, use_wrapper):
    caller = root / f"Caller \u043a\u0430\u0442\u0430\u043b\u043e\u0433 {use_wrapper}"
    game, prefix, proton = (caller / name for name in ("Game コピー", "Prefix \u043a\u043e\u043f\u0438\u044f", "Fake Proton 配布"))
    (game / "BepInEx").mkdir(parents=True)
    (game / "DoujinShopSimulator.exe").touch()
    prefix.mkdir()
    token = "synthetic-arm-token"
    (prefix / ".dojinshi-smoke-arm").write_text(token, encoding="ascii")
    binaries = proton / "files/bin"
    binaries.mkdir(parents=True)
    env = {**os.environ, "DOJINSHI_LAB_PROTON": proton.name, "STEAM_COMPAT_DATA_PATH": str(caller)}
    common = [str(game / "DoujinShopSimulator.exe"), "-hsNoSteam", "-hsMute"]
    if use_wrapper:
        profile, launcher = "modsbase-boot", proton / "proton"
        arguments = ["run", *common, "-hsModSmoke"]
        client = prefix / "steam-client"
        env.pop("STEAM_COMPAT_CLIENT_INSTALL_PATH", None)
        fake_binary(binaries / "wine64", "raise SystemExit('Proton wrapper was bypassed')\n")
    else:
        profile, launcher = "zero-day-release", binaries / "wine64"
        arguments = [*common, "-hsModVerify"]
        client = caller / "Client override"
        client.mkdir()
        env["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = str(client)
    evidence = encode(make_records(*load_profile(profile)))
    fake_binary(launcher, f"""
import os
import sys
from pathlib import Path

assert sys.argv[1:{len(arguments) + 1}] == {arguments!r}
assert os.environ["STEAM_COMPAT_DATA_PATH"] == {str(prefix)!r}
assert os.environ["STEAM_COMPAT_CLIENT_INSTALL_PATH"] == {str(client)!r}
assert list(Path(os.environ["STEAM_COMPAT_CLIENT_INSTALL_PATH"]).iterdir()) == []
assert os.environ["WINEPREFIX"] == {str(prefix / "pfx")!r}
assert os.environ["WINEDLLOVERRIDES"] == "winhttp=n,b"
assert os.environ["WINESERVER"] == {str(binaries / "wineserver")!r}
for key, name in [("CONFIG_HOME", "config"), ("DATA_HOME", "data"),
                  ("CACHE_HOME", "cache"), ("RUNTIME_DIR", "runtime")]:
    assert Path(os.environ["XDG_" + key]) == Path({str(prefix)!r}) / name
run_id = sys.argv[sys.argv.index("-hsModRunId") + 1].encode("ascii")
Path("BepInEx/LogOutput.log").write_bytes({evidence!r}.replace({RUN_ID.encode()!r}, run_id))
""")
    fake_binary(binaries / "wineserver", """
import sys

assert sys.argv[1:] == ["-w"]
""")
    result = subprocess.run([WRAPPER, "--game-copy", game.name, "--prefix", prefix.name,
                             "--profile", profile, "--arm-token", token],
                            cwd=caller, env=env,
                            capture_output=True, text=True, timeout=10, check=False)
    log = prefix / "process.log"
    assert result.returncode == 0, result.stderr + (log.read_text() if log.is_file() else "")
    assert "SMOKE PASS:" in result.stdout
    assert (prefix / ".dojinshi-smoke-used").is_file()


def desktop_socket_discovery(root):
    (root / "X0").touch()
    (root / "wayland-0.lock").touch()
    with (
        socket.socket(socket.AF_UNIX) as x11,
        socket.socket(socket.AF_UNIX) as wayland,
        patch.object(lab, "X11_SOCKET_DIR", root),
        patch.dict(os.environ, {"XDG_RUNTIME_DIR": str(root)}),
    ):
        x11.bind(str(root / "X1"))
        wayland.bind(str(root / "wayland-1"))
        discovered = {}
        lab.desktop_environment(discovered)
        assert discovered == {"DISPLAY": ":1", "WAYLAND_DISPLAY": str(root / "wayland-1")}

        explicit = {"DISPLAY": ":5", "WAYLAND_DISPLAY": "wayland-custom"}
        lab.desktop_environment(explicit)
        assert explicit == {"DISPLAY": ":5", "WAYLAND_DISPLAY": str(root / "wayland-custom")}


def process_cases(root):
    root = Path(root)
    marker = root / "fake-process.log"
    fake_process("pass", marker)
    yield "fake-zero-exit"
    delayed_arm_and_cleanup(root)
    yield "fake-delayed-arm-and-clean-exit"
    relative_launcher_paths(root, use_wrapper=False)
    yield "fake-launcher-relative-unicode-paths"
    relative_launcher_paths(root, use_wrapper=True)
    yield "fake-proton-wrapper-isolation"
    desktop_socket_discovery(root)
    yield "fake-desktop-socket-discovery"
    cases = [
        ("fake-nonzero-exit", "raise SystemExit(7)", RunFailure),
        ("fake-timeout-after-ok", "import time; print('OK', flush=True); time.sleep(30)",
         subprocess.TimeoutExpired),
        ("fake-forced-kill", "import signal,time; signal.signal(signal.SIGTERM, signal.SIG_IGN); "
         "time.sleep(30)", subprocess.TimeoutExpired),
        ("fake-launcher-only", "import subprocess,sys; "
         "subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(30)'])", RunFailure),
    ]
    for name, code, expected in cases:
        try:
            fake_process(code, marker, timeout=0.6)
        except expected:
            yield name
        else:
            raise AssertionError(f"{name} did not reject")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="dojinshi-fake-launcher.") as root:
        for case in process_cases(root):
            print(case)

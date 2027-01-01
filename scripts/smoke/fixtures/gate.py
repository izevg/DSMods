import copy
import io
import subprocess
import tempfile
from pathlib import Path

from .log_cases import RUN_ID, encode, make_records, release_cases
from .process_cases import process_cases
from protocol.evidence import Evidence, validate
from protocol.profiles import PROFILE_DIR, load_profile

ROOT = Path(__file__).resolve().parents[3]
WRAPPER = ROOT / "scripts/validate-smoke-log.sh"


def cli(root, profile, data, expected):
    log = root / "evidence.log"
    log.write_bytes(data)
    result = subprocess.run([WRAPPER, "--profile", profile, "--run-id", RUN_ID, log],
                            cwd=root, capture_output=True, check=False)
    assert result.returncode == expected, result.stderr.decode()


def two_suite_cases():
    profile, digest = load_profile("zero-day-release")
    other = copy.deepcopy(profile["suites"][0])
    other.update(modGuid="com.example.second", checkIds=["SecondModCheck"])
    profile["suites"].append(other)
    rows = make_records(profile, digest)
    wrong_order = rows[:1] + rows[-3:-1] + rows[1:-3] + rows[-1:]
    wrong_catalogs = copy.deepcopy(rows)
    wrong_catalogs[-1][1]["suites"].reverse()
    for name, records, accept in (("two-suite-success", rows, True),
                                  ("two-suite-wrong-rows", wrong_order, False),
                                  ("two-suite-wrong-catalogs", wrong_catalogs, False)):
        actual = validate(io.BytesIO(encode(records)), Evidence(profile, digest, RUN_ID))
        assert (actual is None) == accept, (name, actual)
        yield name


def profile_cases(root):
    for profile_id in ("modsbase-boot", "zero-day-release"):
        profile, digest = load_profile(profile_id)
        valid = encode(make_records(profile, digest))
        cli(root, profile_id, valid, 0)
        yield f"valid-{profile_id}"
        cli(root, profile_id, valid.replace(b"\n", b"\r\n"), 0)
        yield f"valid-crlf-{profile_id}"

    profile = "modsbase-boot"
    (root / f"{profile}.json").write_bytes((PROFILE_DIR / f"{profile}.json").read_bytes() + b"\n")
    try:
        load_profile(profile, root)
    except ValueError as error:
        assert str(error) == "profile digest mismatch"
        yield "tampered-profile-file"
    else:
        raise AssertionError("tampered profile file passed")


def gate(root):
    yield from profile_cases(root)
    yield from two_suite_cases()
    for name, data in release_cases():
        cli(root, "zero-day-release", data, 1)
        yield name
    yield from process_cases(root)
    result = subprocess.run([WRAPPER, "legacy.log"], capture_output=True, check=False)
    assert result.returncode == 2
    yield "legacy-usage-rejected"
    result = subprocess.run([ROOT / "scripts/smoke-test.sh"], capture_output=True, check=False)
    assert result.returncode == 2
    yield "unarmed-launcher-rejected"


def main():
    with tempfile.TemporaryDirectory(prefix="dojinshi-smoke-gate-test.") as path:
        cases = list(gate(Path(path)))
    print(f"Smoke gate Protocol v2 tests passed ({len(cases)}/{len(cases)} cases).")


if __name__ == "__main__":
    main()

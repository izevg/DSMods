from copy import deepcopy
import io
import json
from pathlib import Path
import subprocess

from protocol.evidence import Evidence, validate
from protocol.profiles import PROFILE_DIR, load_profile

LOG_WRAPPER = Path(__file__).resolve().parents[3] / "scripts/validate-smoke-log.sh"
RUN_ID = "synthetic-v2"
INFO = "[Info   :  ModProbe] "
TAGS = {"START": "[ModSmoke]", "COMPLETE": "[ModSmoke]",
        "RESULT": "[ModVerify]", "SUMMARY": "[ModVerify]"}
CATALOG_FIELDS = ("modGuid", "moduleIds", "methodSignatures", "patchedMethods", "registrationSha256")


def make_records(profile, digest):
    context = {key: profile[key] for key in ("profileId", "mode")}
    context["profileSha256"] = digest
    records = [("START", dict(context, sandboxAccepted=True))]
    for suite in profile["suites"]:
        guid = suite["modGuid"]
        records.extend(("RESULT", dict(modGuid=guid, checkId=check_id, status="PASS",
                                       reasonCode="", detail="")) for check_id in suite["checkIds"])
        count = len(suite["checkIds"])
        records.append(("SUMMARY", dict(modGuid=guid, passed=count, failed=0, skipped=0, expected=count)))
    catalogs = [{key: suite[key] for key in CATALOG_FIELDS} for suite in profile["suites"]]
    complete = dict(context, status="OK", reasonCode="", detail="",
                    failedModules=0, exceptions=0, suites=catalogs)
    return [*records, ("COMPLETE", complete)]


def encode(records):
    return "".join(INFO + TAGS[kind] + " " + kind + " "
                   + json.dumps(dict(value, schema=2, runId=RUN_ID), separators=(",", ":")) + "\n"
                   for kind, value in records).encode()


def valid_log(profile):
    return encode(make_records(*load_profile(profile)))


def changed(records, index, **values):
    modified = deepcopy(records)
    modified[index][1].update(values)
    return encode(modified)


def catalog_changed(records, **values):
    modified = deepcopy(records)
    modified[-1][1]["suites"][0].update(values)
    return encode(modified)


def shape_cases(rows):
    valid = encode(rows)
    yield "missing-summary", encode(rows[:-2] + rows[-1:])
    yield "missing-complete", encode(rows[:-1])
    yield "missing-start", encode(rows[1:])
    yield "missing-result", encode(rows[:2] + rows[3:])
    yield "zero-rows-forged-total", encode(rows[:1] + rows[-2:])
    yield "forged-totals", changed(rows, -2, passed=100)
    yield "wrong-suite", changed(rows, -2, modGuid="com.example.other")
    yield "bool-count", changed(rows, -1, exceptions=False)
    yield "float-count", changed(rows, -2, passed=12.0)
    yield "extra-key", changed(rows, 1, unexpected="")
    yield "missing-key", valid.replace(b',"checkId":"TcgPromoAndHeldPack"', b"", 1)
    yield "duplicate-nested-key", valid.replace(b'"moduleIds":', b'"moduleIds":[],"moduleIds":', 1)
    yield "wrong-schema", valid.replace(b'"schema":2', b'"schema":1', 1)
    yield "unaccepted-sandbox", changed(rows, 0, sandboxAccepted=False)


def catalog_cases(rows):
    suite = rows[-1][1]["suites"][0]
    methods = suite["methodSignatures"]
    yield "missing-module", catalog_changed(rows, moduleIds=suite["moduleIds"][:-1])
    yield "out-of-order-modules", catalog_changed(rows, moduleIds=suite["moduleIds"][::-1])
    yield "duplicate-method", catalog_changed(rows, methodSignatures=[methods[0], *methods[:-1]])
    yield "wrong-patch-count", catalog_changed(rows, patchedMethods=94)
    yield "same-count-replaced-method", catalog_changed(rows, methodSignatures=[*methods[:-1], "zz"])
    yield "same-count-removed-registration", catalog_changed(rows, registrationSha256="0" * 64)
    yield "failed-module", changed(rows, -1, failedModules=1)
    yield "exception-count", changed(rows, -1, exceptions=1)


def lifecycle_cases(rows):
    valid = encode(rows)
    failure = changed(rows[:2], 1, status="FAIL", reasonCode="CHECK_FAILED", detail="failure")
    yield "failed-check", failure + encode(rows[2:])
    yield "late-error", valid + b"[Error  :      Unity] teardown failure\n"
    yield "missing-reason", changed(rows, 1, status="FAIL")
    yield "skipped-check", changed(rows, 1, status="SKIP", reasonCode="SKIP", detail="skip")
    yield "failed-check-long-tail", failure + b"diagnostic noise\n" * 25000 + encode(rows[2:])
    yield "duplicate-start", encode(rows[:1] + rows)
    yield "duplicate-complete", valid + encode(rows[-1:])
    yield "duplicate-summary", encode(rows[:-1] + rows[-2:])
    yield "preflight-rejection", changed(rows[-1:], 0, status="REJECTED", reasonCode="PREFLIGHT")
    yield "stale-run-id", valid.replace(RUN_ID.encode(), b"another-session", 1)
    yield "wrong-mode", changed(rows, 0, mode="boot")
    yield "wrong-profile", changed(rows, -1, profileId="modsbase-boot")
    yield "wrong-profile-digest", changed(rows, -1, profileSha256="0" * 64)


def binary_cases(valid):
    yield "empty", b""
    yield "bad-utf8", valid + b"\xff\n"
    yield "bom", b"\xef\xbb\xbf" + valid
    yield "embedded-cr", valid.replace(b"\n", b"\r\r\n", 1)
    yield "embedded-control", b"bad\x00\n" + valid
    yield "escaped-control", valid.replace(b'"detail":""', b'"detail":"\\u0000"', 1)
    yield "truncation", valid[:-1]
    yield "oversize", b"Z" * (256 * 1024) + b"\n" + valid
    yield "duplicate-tags", valid.replace(b"COMPLETE {", b"COMPLETE [ModVerify] {")
    yield "untrusted-source", valid.replace(INFO.encode(), b"[Info   :     Unity] ")
    yield "malformed-prefix", b"prepend " + valid
    yield "appended-garbage", valid[:-1] + b" garbage\n"
    yield "embedded-tag", valid + b"message [ModSmoke] anywhere\n"
    yield "wrong-log-level", valid.replace(b"[Info   :", b"[Debug  :", 1)


def release_cases():
    profile, digest = load_profile("zero-day-release")
    rows = make_records(profile, digest)
    yield from shape_cases(rows)
    yield from catalog_cases(rows)
    yield from lifecycle_cases(rows)
    yield from binary_cases(encode(rows))


def check_cli(root, profile, data, expected):
    log = root / "evidence.log"
    log.write_bytes(data)
    result = subprocess.run([LOG_WRAPPER, "--profile", profile, "--run-id", RUN_ID, log],
                            cwd=root, capture_output=True, check=False)
    assert result.returncode == expected, result.stderr.decode()


def two_suite_cases():
    profile, digest = load_profile("zero-day-release")
    other = deepcopy(profile["suites"][0])
    other.update(modGuid="com.example.second", checkIds=["SecondModCheck"])
    profile["suites"].append(other)
    rows = make_records(profile, digest)
    wrong_order = rows[:1] + rows[-3:-1] + rows[1:-3] + rows[-1:]
    wrong_catalogs = deepcopy(rows)
    wrong_catalogs[-1][1]["suites"].reverse()
    for name, records, accept in (("two-suite-success", rows, True),
                                  ("two-suite-wrong-rows", wrong_order, False),
                                  ("two-suite-wrong-catalogs", wrong_catalogs, False)):
        actual = validate(io.BytesIO(encode(records)), Evidence(profile, digest, RUN_ID))
        assert (actual is None) == accept, (name, actual)
        yield name


def profile_cases(root):
    for profile_id in ("modsbase-boot", "zero-day-release"):
        valid = valid_log(profile_id)
        check_cli(root, profile_id, valid, 0)
        yield f"valid-{profile_id}"
        check_cli(root, profile_id, valid.replace(b"\n", b"\r\n"), 0)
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


def log_cases(root):
    yield from profile_cases(root)
    yield from two_suite_cases()
    for name, data in release_cases():
        check_cli(root, "zero-day-release", data, 1)
        yield name

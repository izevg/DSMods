import re
import unicodedata

from .profiles import read_json

MAX_LINE = 256 * 1024
RESERVED = re.compile(r"\[Mod(?:Smoke|Verify)\]", re.IGNORECASE | re.ASCII)
RECORD = re.compile(r"\[Info   :  ModProbe\] (\[ModSmoke\] (?:START|COMPLETE)|"
                    r"\[ModVerify\] (?:RESULT|SUMMARY)) (\{.*\})")
RUNTIME_ERROR = re.compile(r"^\[(?:Error  |Fatal  ):|\[ModProbeDiag\].*"
                           r"\b(?:exception|error|fatal)\b|"
                           r"^\s*(?:[\w.]*Exception\s*:|Crash!!!)", re.IGNORECASE)
COMMON = dict(schema=int, runId=str)
CONTEXT = dict(mode=str, profileId=str, profileSha256=str)
REASON = dict(status=str, reasonCode=str, detail=str)
SHAPES = {
    "START": dict(COMMON, **CONTEXT, sandboxAccepted=bool),
    "RESULT": dict(COMMON, **REASON, modGuid=str, checkId=str),
    "SUMMARY": dict(COMMON, modGuid=str, passed=int, failed=int, skipped=int, expected=int),
    "COMPLETE": dict(COMMON, **CONTEXT, **REASON, failedModules=int, exceptions=int, suites=list),
}
SUITE = dict(modGuid=str, moduleIds=list, methodSignatures=list, patchedMethods=int,
             registrationSha256=str)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def safe_text(value):
    return not any(unicodedata.category(char) in ("Cc", "Cf", "Cs") for char in value)


def check_value(value, kind):
    require(type(value) is kind, "invalid field type")
    if kind is int:
        require(0 <= value <= 2_147_483_647, "integer outside wire range")
    if kind is str:
        require(safe_text(value) and not RESERVED.search(value), "unsafe string field")


def check_fields(value, shape):
    require(type(value) is dict and value.keys() == shape.keys(), "wrong record fields")
    for key, kind in shape.items():
        check_value(value[key], kind)


def decode_line(raw):
    require(len(raw) <= MAX_LINE and raw.endswith(b"\n"), "oversize or truncated line")
    return raw.removesuffix(b"\n").removesuffix(b"\r").decode("utf-8", errors="strict")


def parse_line(raw):
    line = decode_line(raw)
    require(safe_text(line), "BOM or embedded control")
    require(not RUNTIME_ERROR.search(line), "runtime error in log")
    tags = RESERVED.findall(line)
    if not tags:
        return None
    match = RECORD.fullmatch(line)
    require(len(tags) == 1 and match is not None, "malformed reserved record prefix")
    kind = match[1].split()[1]
    value = read_json(match[2])
    check_fields(value, SHAPES[kind])
    return kind, value

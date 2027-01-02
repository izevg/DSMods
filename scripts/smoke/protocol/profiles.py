import hashlib
import json
import re
from pathlib import Path

PROFILE_DIR = Path(__file__).resolve().parents[1] / "profiles"
PINS = {
    "modsbase-boot": "857c3db3065d1ba7f9d9f87dd0056d9eeb7321b04d76caa88a562f76a4ef6fb2",
    "zero-day-release": "f516a1617e258ec3be618829b0466b23638bf71eda1ed1e8882ce5900f395ffa",
}
RUN_ID = re.compile(r"[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}", re.ASCII)


def unique_keys(pairs):
    fields = {}
    for key, value in pairs:
        if key in fields:
            raise ValueError(f"duplicate key {key!r}")
        fields[key] = value
    return fields


def invalid_number(value):
    raise ValueError(f"invalid numeric token {value!r}")


def read_json(source):
    return json.loads(source, object_pairs_hook=unique_keys,
                      parse_float=invalid_number, parse_constant=invalid_number)


def load_profile(profile_id, directory=PROFILE_DIR):
    expected = PINS.get(profile_id)
    if expected is None:
        raise ValueError("unknown profile")
    data = (directory / f"{profile_id}.json").read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    if digest != expected:
        raise ValueError("profile digest mismatch")
    return read_json(data.decode("utf-8")), digest

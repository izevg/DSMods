#!/usr/bin/env python3
import argparse
import sys
from pathlib import Path

from protocol.evidence import Evidence, validate
from protocol.profiles import PINS, RUN_ID, load_profile


def main(argv=None):
    parser = argparse.ArgumentParser(description="Validate closed Protocol v2 evidence")
    parser.add_argument("--profile", required=True, choices=PINS)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("log", type=Path)
    args = parser.parse_args(argv)
    if not RUN_ID.fullmatch(args.run_id):
        parser.error("invalid run ID")
    try:
        profile, digest = load_profile(args.profile)
        with args.log.open("rb") as log:
            failure = validate(log, Evidence(profile, digest, args.run_id))
    except (OSError, ValueError) as error:
        print(f"SMOKE INPUT ERROR: {error}", file=sys.stderr)
        return 2
    if failure is not None:
        print(f"SMOKE FAIL: {failure}", file=sys.stderr)
        return 1
    print("SMOKE PASS: Protocol v2 evidence accepted.")
    return 0


if __name__ == "__main__":
    sys.exit(main())

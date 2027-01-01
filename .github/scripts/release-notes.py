#!/usr/bin/env python3
"""Write notes.md using a curated changelog section or git-cliff notes from stdin."""

import argparse
from pathlib import Path
import re
import sys


def curated_section(changelog, version):
    section = re.search(rf"^## {re.escape(version)}[ \t]*\n.*?(?=^##[ \t]|\Z)", changelog, re.M | re.S)
    return section.group() if section else ""


def install_footer(version, repository):
    return f"""## Install and verify

- `DojinshiShop-AllInOne-v{version}.zip` installs both mods.
- For separate installs, extract `DojinshiShop-ModsBase-v{version}.zip` first, then `DojinshiShop-ZeroDay-v{version}.zip`.

Compare your download's SHA-256 hash with the matching line in `SHA256SUMS.txt`.
To verify build provenance, run `gh attestation verify <archive> --repo {repository}`.
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("version")
    parser.add_argument("repository")
    args = parser.parse_args()

    changelog = Path("CHANGELOG.md").read_text(encoding="utf-8")
    notes = curated_section(changelog, args.version) or sys.stdin.read().strip()
    if notes and not notes.endswith("\n"):
        notes += "\n"
    if notes and not notes.endswith("\n\n"):
        notes += "\n"
    Path("notes.md").write_text(notes + install_footer(args.version, args.repository), encoding="utf-8")


if __name__ == "__main__":
    main()

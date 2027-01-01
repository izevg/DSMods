#!/usr/bin/env python3
"""Check the direct file and directory counts in the physical checkout."""

import argparse
import os
from pathlib import Path
import stat
import sys

EXCLUDED = {"bin", "obj", ".git", ".decompiled", ".orca", "dist", "TestResults", "__pycache__"}


def inspect(root):
    if not stat.S_ISDIR(root.lstat().st_mode):
        raise NotADirectoryError(root)
    pending = [root]
    violations = []
    scanned = 0
    while pending:
        directory = pending.pop()
        with os.scandir(directory) as entries:
            files = 0
            children = []
            for entry in entries:
                if entry.is_dir(follow_symlinks=False):
                    if entry.name not in EXCLUDED:
                        children.append(Path(entry.path))
                else:
                    files += 1
        pending.extend(children)
        if directory == root:
            continue
        scanned += 1
        if files > 4 or len(children) > 8:
            violations.append((directory.relative_to(root).as_posix(), files, len(children)))
    return scanned, sorted(violations)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", required=True, type=Path)
    args = parser.parse_args()
    try:
        scanned, violations = inspect(args.root)
    except OSError as error:
        print(f"Rule 4/8 scan failed: {error}", file=sys.stderr)
        return 2
    for directory, files, children in violations:
        print(f"{directory}: {files} files (max 4), {children} directories (max 8)")
    print(f"Rule 4/8: {scanned} directories checked, {len(violations)} violations.")
    return 1 if violations else 0


if __name__ == "__main__":
    sys.exit(main())

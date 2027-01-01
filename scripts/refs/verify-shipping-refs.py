#!/usr/bin/env python3
"""Validate the exact contents and managed identities of a shipping snapshot."""

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import stat
import struct
import sys

from managed_metadata import assembly_identity

LOCK = Path(__file__).resolve().parents[2] / "build" / "shipping-refs.lock.json"
STEAM_COMPONENTS = {"steam", ".steam", "steamapps"}


def is_reparse_point(status):
    return bool(getattr(status, "st_file_attributes", 0) & 0x400)


def reject_linked_components(path):
    for component in reversed((path, *path.parents)):
        status = component.lstat()
        if stat.S_ISLNK(status.st_mode) or is_reparse_point(status):
            raise ValueError(f"symlink or reparse point: {component}")


def check_components(path, *, outside_steam=True, canonical=True):
    if not path.is_absolute() or any(part == ".." for part in path.parts):
        raise ValueError(f"expected an absolute path without parent traversal: {path}")
    if outside_steam and STEAM_COMPONENTS.intersection(map(str.casefold, path.parts)):
        raise ValueError(f"shipping snapshot must be outside Steam: {path}")
    reject_linked_components(path)
    if canonical and path.resolve(strict=True) != path:
        raise ValueError(f"non-canonical path: {path}")


def load_lock():
    lock = json.loads(LOCK.read_text(encoding="utf-8"))
    if lock["schemaVersion"] != 1 or not lock["files"]:
        raise ValueError("unsupported or empty shipping reference lock")
    entries = {}
    casefolded = set()
    for entry in lock["files"]:
        name = entry["path"]
        relative = PurePosixPath(name)
        valid_parent = relative.parent.as_posix() in {"Managed", "BepInEx/core"}
        if (
            not valid_parent
            or name != relative.as_posix()
            or name.casefold() in casefolded
            or "\\" in name
            or relative.suffix != ".dll"
        ):
            raise ValueError(f"invalid or ambiguous lock path: {name}")
        casefolded.add(name.casefold())
        entries[name] = entry
    return entries


def fingerprint(info):
    # On Windows Python 3.12, lstat and fstat agree on birth time but report different ctimes.
    timestamp = info.st_ctime_ns
    if hasattr(info, "st_file_attributes"):
        timestamp = getattr(info, "st_birthtime_ns", timestamp)
    return info.st_dev, info.st_ino, info.st_mode, info.st_nlink, info.st_size, info.st_mtime_ns, timestamp


def read_regular(path):
    before = path.lstat()
    if not stat.S_ISREG(before.st_mode) or before.st_nlink != 1:
        raise ValueError(f"expected an unaliased regular file: {path}")
    flags = os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0) | getattr(os, "O_NONBLOCK", 0) | getattr(os, "O_BINARY", 0)
    descriptor = os.open(path, flags)
    with os.fdopen(descriptor, "rb") as stream:
        opened = os.fstat(stream.fileno())
        if fingerprint(opened) != fingerprint(before):
            raise ValueError(f"file changed while opening: {path}")
        data = stream.read()
        after = os.fstat(stream.fileno())
        if fingerprint(after) != fingerprint(opened) or after.st_ctime_ns != opened.st_ctime_ns:
            raise ValueError(f"file changed while reading: {path}")
    if len(data) != before.st_size or fingerprint(path.lstat()) != fingerprint(before):
        raise ValueError(f"file changed while reading: {path}")
    return data


def verify_file(data, name, entry):
    digest = hashlib.sha256(data).hexdigest()
    if digest != entry["sha256"]:
        raise ValueError(f"SHA-256 mismatch: {name}")
    actual = assembly_identity(data)
    expected = entry["simpleName"], entry["mvid"], entry["assemblyVersion"]
    if actual != expected:
        raise ValueError(f"assembly identity mismatch: {name}: expected {expected}, found {actual}")


def exact_members(root, entries):
    directories = {PurePosixPath(name).parent.as_posix() for name in entries}
    directories.add("BepInEx")
    seen = set()
    pending = [root]
    while pending:
        for child in sorted(pending.pop().iterdir()):
            relative = child.relative_to(root).as_posix()
            status = child.lstat()
            if is_reparse_point(status):
                raise ValueError(f"reparse point in snapshot: {relative}")
            if stat.S_ISDIR(status.st_mode) and relative in directories:
                pending.append(child)
            elif stat.S_ISREG(status.st_mode) and relative in entries:
                seen.add(relative)
            else:
                raise ValueError(f"unexpected snapshot entry: {relative}")
    if missing := entries.keys() - seen:
        raise ValueError(f"missing locked files: {', '.join(sorted(missing))}")


def verify_snapshot(root, entries):
    check_components(root)
    exact_members(root, entries)
    for name, entry in sorted(entries.items()):
        verify_file(read_regular(root / name), name, entry)


def validate_provision_paths(managed, core, destination):
    for source in (managed, core):
        check_components(source, outside_steam=False)
        if not source.is_dir():
            raise NotADirectoryError(source)
    check_components(destination.parent)
    if not destination.is_absolute() or destination.is_relative_to(LOCK.parents[1]):
        raise ValueError("destination must be a fresh absolute path outside the checkout")
    if STEAM_COMPONENTS.intersection(map(str.casefold, destination.parts)):
        raise ValueError(f"shipping snapshot must be outside Steam: {destination}")
    if any(
        source.is_relative_to(destination) or destination.is_relative_to(source)
        for source in (managed, core)
    ):
        raise ValueError("source and destination must be separate trees")


def validate_source_names(source, expected):
    matches = {}
    for path in source.iterdir():
        key = path.name.casefold()
        if key in expected:
            matches.setdefault(key, []).append(path.name)
    for key, name in expected.items():
        if matches.get(key) != [name]:
            raise ValueError(f"missing or ambiguous source file: {source / name}")


def copy_locked_files(managed, core, destination, entries):
    managed_names = {}
    core_names = {}
    for name in entries:
        relative = PurePosixPath(name)
        names = managed_names if relative.parent.name == "Managed" else core_names
        names[relative.name.casefold()] = relative.name
    validate_source_names(managed, managed_names)
    validate_source_names(core, core_names)
    for name, entry in sorted(entries.items()):
        relative = PurePosixPath(name)
        source = managed if relative.parent.name == "Managed" else core
        data = read_regular(source / relative.name)
        verify_file(data, name, entry)
        target = destination / name
        target.parent.mkdir(parents=True, exist_ok=True)
        with target.open("xb") as stream:
            stream.write(data)


def provision(managed, core, destination, entries):
    validate_provision_paths(managed, core, destination)
    destination.mkdir(mode=0o700)
    try:
        copy_locked_files(managed, core, destination, entries)
        verify_snapshot(destination, entries)
    except (OSError, ValueError, KeyError, IndexError, struct.error):
        shutil.rmtree(destination)
        raise

    for child in sorted(destination.rglob("*"), key=lambda path: len(path.parts), reverse=True):
        child.chmod(0o500 if child.is_dir() else 0o400)
    destination.chmod(0o500)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("snapshot", nargs="?", default=os.getenv("DOJINSHI_SHIPPING_REFS"))
    parser.add_argument("--provision-from", nargs=2, metavar=("MANAGED", "BEPINEX_CORE"))
    args = parser.parse_args()
    if not args.snapshot:
        parser.error("supply an absolute snapshot path or DOJINSHI_SHIPPING_REFS")
    root = Path(args.snapshot)
    try:
        entries = load_lock()
        if args.provision_from:
            provision(*map(Path, args.provision_from), root, entries)
        else:
            verify_snapshot(root, entries)
    except (OSError, ValueError, KeyError, IndexError, struct.error) as error:
        print(f"Shipping reference verification failed: {error}", file=sys.stderr)
        return 1
    print(f"Verified {len(entries)} shipping reference assemblies at {root}.")
    return 0


if __name__ == "__main__":
    sys.exit(main())

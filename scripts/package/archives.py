"""Build and validate deterministic archives and publish a complete asset set."""

from datetime import datetime, timezone
from hashlib import sha256
import os
from pathlib import Path, PurePosixPath
import re
import stat
import subprocess
import zipfile

from descriptors import safe_parts

ZIP_MIN_EPOCH = int(datetime(1980, 1, 1, tzinfo=timezone.utc).timestamp())
ZIP_MAX_EPOCH = int(datetime(2107, 12, 31, 23, 59, 58, tzinfo=timezone.utc).timestamp())


def zip_timestamp(source_root=None):
    """Return a reproducible UTC ZIP timestamp for the checked-out release."""
    configured = os.environ.get("SOURCE_DATE_EPOCH")
    if configured is None:
        root = source_root if source_root is not None else Path(__file__).resolve().parents[2]
        configured = subprocess.check_output(["git", "log", "-1", "--format=%ct"], cwd=root, text=True).strip()
    if not re.fullmatch(r"-?[0-9]+", configured):
        raise ValueError("SOURCE_DATE_EPOCH must be an integer Unix timestamp")
    epoch = int(configured)
    if not ZIP_MIN_EPOCH <= epoch <= ZIP_MAX_EPOCH:
        raise ValueError("ZIP timestamp is outside the 1980-2107 UTC range")
    utc = datetime.fromtimestamp(epoch, timezone.utc)
    return utc.year, utc.month, utc.day, utc.hour, utc.minute, utc.second & ~1


def digest(data):
    return sha256(data).hexdigest()


def manifest_path(name):
    return f"manifests/{name}/manifest.json"


def zip_name(name, version):
    return f"DojinshiShop-{name}-v{version}.zip"


def sidecar_name(name):
    return f"DojinshiShop-{name}.manifest.json"


def validate_paths(names):
    entries = set()
    spellings = {}
    folders = set()
    for name in names:
        parts = safe_parts(name)
        for length in range(1, len(parts) + 1):
            prefix = "/".join(parts[:length])
            key = prefix.casefold()
            if spellings.setdefault(key, prefix) != prefix:
                raise ValueError(f"case-folded ZIP collision: {prefix}")
            if length < len(parts):
                folders.add(prefix)
        if name in entries:
            raise ValueError(f"duplicate ZIP entry: {name}")
        entries.add(name)
    if folders & entries:
        raise ValueError(f"ZIP file/directory collision: {sorted(folders & entries)}")


def read_zip(path):
    with zipfile.ZipFile(path) as archive:
        entries = archive.infolist()
        # orig_filename retains any NUL suffix that ZipInfo strips from filename.
        validate_paths(entry.orig_filename for entry in entries)
        for entry in entries:
            mode = stat.S_IFMT(entry.external_attr >> 16)
            if mode not in (0, stat.S_IFREG) or entry.external_attr & 0x10:
                raise ValueError(f"non-regular ZIP entry: {entry.filename}")
        return {entry.filename: archive.read(entry) for entry in entries}


def write_zip(path, entries, timestamp=None):
    if timestamp is None:
        timestamp = zip_timestamp()
    validate_paths(entries)
    with zipfile.ZipFile(path, "x", allowZip64=False) as archive:
        for name, data in sorted(entries.items()):
            info = zipfile.ZipInfo(name, timestamp)
            info.create_system = 3
            info.external_attr = (stat.S_IFREG | 0o644) << 16
            archive.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    if read_zip(path) != entries:
        raise ValueError(f"ZIP verification failed: {path.name}")


def checksums(folder, names):
    return "".join(
        f"{digest((folder / name).read_bytes())}  {name}\n"
        for name in sorted(names, key=lambda name: name.encode("ascii"))
    ).encode("ascii")


def publish(stage, target):
    if target.resolve() != target:
        raise ValueError(f"unsafe output path: {target}")
    if target.is_dir() and not any(target.iterdir()):
        target.rmdir()
    try:
        stage.rename(target)
    except OSError:
        verify_existing(stage, target)


def verify_existing(stage, target):
    expected = {path.name for path in stage.iterdir()}
    if target.is_symlink() or not target.is_dir() or {path.name for path in target.iterdir()} != expected:
        raise ValueError(f"conflicting output directory: {target}")
    for name in expected:
        existing = target / name
        if existing.is_symlink() or not existing.is_file() or existing.read_bytes() != (stage / name).read_bytes():
            raise ValueError(f"conflicting output bytes: {existing}")


def install_into(root, entries):
    """Extract a verified entry map into a disposable install root."""
    validate_paths(entries)
    for name in entries:
        relative = PurePosixPath(name)
        target = root.joinpath(*relative.parts)
        if target.resolve() != target or target.exists():
            raise ValueError(f"install collision: {name}")
    for name, data in entries.items():
        target = root / name
        target.parent.mkdir(parents=True, exist_ok=True)
        with target.open("xb") as stream:
            stream.write(data)

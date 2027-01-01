"""Build and validate deterministic archives and publish a complete asset set."""

from hashlib import sha256
from pathlib import PurePosixPath
import stat
import zipfile

from descriptors import safe_parts

TIMESTAMP = (1980, 1, 1, 0, 0, 0)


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


def write_zip(path, entries):
    validate_paths(entries)
    with zipfile.ZipFile(path, "x", allowZip64=False) as archive:
        for name, data in sorted(entries.items()):
            info = zipfile.ZipInfo(name, TIMESTAMP)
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

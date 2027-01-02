"""Build the locked shipping assemblies and stage standalone or bundle assets."""

import argparse
from dataclasses import dataclass
import json
import os
from pathlib import Path
import shutil
import stat
import struct
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree
from zipfile import BadZipFile

from archives import checksums, digest, manifest_path, publish, sidecar_name, write_zip, zip_name, zip_timestamp
from descriptors import dependency_order, discover, load_json, origin_repository, verify_publisher, verify_tag

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts/refs"))
from managed_metadata import assembly_identity, assembly_metadata, plugin_attributes

TARGET = "netstandard2.1"
BUILD_INPUTS = (
    "build", "src", "scripts/refs", "scripts/smoke/profiles", ".editorconfig",
    "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props",
    "NuGet.config", "global.json",
)


@dataclass(frozen=True, kw_only=True)
class AssetStageContext:
    mods: dict[str, dict]
    release: dict
    game: dict
    dlls: dict[str, dict[str, bytes]]


def run(root, *args):
    subprocess.run(args, cwd=root, check=True)


def copy_sources(root, destination):
    paths = subprocess.check_output(["git", "ls-files", "-z", "--", *BUILD_INPUTS], cwd=root)
    for name in os.fsdecode(paths).split("\0")[:-1]:
        source = root / name
        if source.resolve() != source or not source.is_file():
            raise ValueError(f"expected a regular tracked build input: {source}")
        target = destination / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, target)


def build(root, closure, refs):
    run(root, sys.executable, "-B", "scripts/refs/verify-shipping-refs.py", str(refs))
    feed = Path(os.environ.get("DOJINSHI_NUGET_FEED", Path.home() / ".nuget/packages")).absolute()
    projects = project_graph(root, [root / mod["project"] for mod in closure.values()])
    run(root, "dotnet", "new", "sln", "--name", "Package", "--no-update-check")
    run(root, "dotnet", "sln", "Package.sln", "add", *projects)
    run(
        root, "dotnet", "restore", "Package.sln", "--locked-mode", "--configfile", "NuGet.config",
        "--source", str(feed), "--nologo",
    )
    run(
        root, "dotnet", "build", "Package.sln", "--configuration", "Release", "--no-restore", "--nologo",
        f"-p:ShippingRefsDir={refs}", "-p:Deterministic=true", "-p:ContinuousIntegrationBuild=true",
        f"-p:PathMap={root}=/_/", "-p:DebugType=none", "-p:DebugSymbols=false",
    )


def project_graph(root, pending):
    projects = set()
    while pending:
        path = pending.pop()
        if path in projects:
            continue
        if not path.is_relative_to(root / "src") or path.suffix != ".csproj":
            raise ValueError(f"non-shipping project in package closure: {path}")
        projects.add(path)
        references = ElementTree.parse(path).findall(".//ProjectReference")
        pending.extend((path.parent / item.attrib["Include"]).resolve(strict=True) for item in references)
    return sorted(path.relative_to(root).as_posix() for path in projects)


def manifest(mod, mods, publisher, game, dlls):
    return {
        "name": mod["id"],
        "version_number": mod["version"],
        "website_url": publisher["websiteUrl"],
        "description": mod["description"],
        "dependencies": [
            f"{publisher['namespace']}-{mods[dep]['id']}-{minimum}"
            for dep, minimum in sorted(mod["minimums"].items())
        ],
        "schema_version": 1,
        "id": mod["id"],
        "guid": mod["guid"],
        "game_build": game["game"]["reportedBuildId"],
        "bepinex_version": game["loaderVersion"],
        "soft_dependencies": [],
        "incompatibilities": [],
        "load_order_hints": [],
        "files": [{"path": path, "sha256": digest(data)} for path, data in sorted(dlls.items())],
    }


def inspect_dlls(root, mod, mods):
    project = root / mod["project"]
    output = project.parent / "bin" / "Release" / TARGET
    entry = f"{project.stem}.dll"
    dlls = {}
    for name in mod["dlls"]:
        path = output / name
        if path.resolve(strict=True) != path or not path.is_file():
            raise ValueError(f"unsafe DLL output: {path}")
        dlls[name] = path.read_bytes()
        simple, _, version = assembly_identity(dlls[name])
        if name != f"{simple}.dll" or version != f"{mod['version']}.0":
            raise ValueError(f"assembly identity/version mismatch: {name}")
    verify_plugin(dlls, entry, mod, mods)
    return {f"{mod['installDirectory']}/{name}": data for name, data in dlls.items()}


def verify_plugin(dlls, entry, mod, mods):
    domain, = dlls.keys() - {entry}
    entries = plugin_attributes(dlls[entry])
    plugin = [(mod["guid"], f"DojinshiShop {mod['id']}", mod["version"])]
    required = sorted((mods[name]["guid"], floor) for name, floor in mod["minimums"].items())
    if len(entries) != 1 or entries[0][0] != plugin or sorted(entries[0][1]) != required:
        raise ValueError(f"plugin attributes do not match package descriptor: {entry}")
    if plugin_attributes(dlls[domain]):
        raise ValueError(f"unexpected plugin entry in {domain}")
    recorded = [value for key, value in assembly_metadata(dlls[entry]) if key == "DojinshiShop.Package.DomainSha256"]
    if [value.lower() for value in recorded] != [digest(dlls[domain])]:
        raise ValueError(f"plugin references a different Domain build: {entry}")


def package_entries(mod, mods, release, game, dlls):
    payload = manifest(mod, mods, release["publisher"], game, dlls)
    sidecar = (json.dumps(payload, indent=2, ensure_ascii=False) + "\n").encode("utf-8")
    return {**dlls, manifest_path(mod["id"]): sidecar}


def stage_assets(stage, selection, context, *, bundle=False):
    all_entries = {}
    names = []
    timestamp = zip_timestamp(ROOT)
    for name in selection:
        mod = context.mods[name]
        entries = package_entries(mod, context.mods, context.release, context.game, context.dlls[name])
        archive, external = zip_name(name, mod["version"]), sidecar_name(name)
        write_zip(stage / archive, entries, timestamp=timestamp)
        (stage / external).write_bytes(entries[manifest_path(name)])
        names.extend((archive, external))
        if all_entries.keys() & entries.keys():
            raise ValueError(f"bundle entry collision for {name}")
        all_entries.update(entries)
    if bundle:
        name = zip_name("AllInOne", context.release["version"])
        write_zip(stage / name, all_entries, timestamp=timestamp)
        (stage / "SHA256SUMS.txt").write_bytes(checksums(stage, [*names, name]))


def make_assets(source, refs, stage, mods, release, mod):
    selection = [mod] if mod else release["mods"]
    closure = dependency_order(mods, selection)
    build(source, closure, refs)
    dlls = {name: inspect_dlls(source, descriptor, mods) for name, descriptor in closure.items()}
    game = load_json(source / "build/shipping-refs.lock.json")
    context = AssetStageContext(mods=mods, release=release, game=game, dlls=dlls)
    stage_assets(stage, selection, context, bundle=not mod)


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    choice = parser.add_mutually_exclusive_group(required=True)
    choice.add_argument("--mod")
    choice.add_argument("--release-set", action="store_true")
    parser.add_argument("--shipping-refs", type=Path, required=True)
    parser.add_argument("--out-dir", type=Path)
    parser.add_argument("--public-release", action="store_true")
    parser.add_argument("--tag", help="verify the tag against the bundle version")
    return parser.parse_args()


def windows_output_path(path):
    # Keep the symlink and junction checks while allowing short names in the input.
    if ".." in path.parts:
        raise ValueError(f"unsafe output path: {path}")
    for component in reversed((path, *path.parents)):
        try:
            info = component.lstat()
        except FileNotFoundError:
            break
        if stat.S_ISLNK(info.st_mode) or info.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise ValueError(f"unsafe output path: {path}")
    return path.resolve()


def output_path(args, mods, release):
    if args.out_dir:
        path = args.out_dir.absolute()
        return windows_output_path(path) if os.name == "nt" else path
    if args.mod:
        return ROOT / "dist/packages" / args.mod / f"v{mods[args.mod]['version']}"
    return ROOT / "dist/release" / f"v{release['version']}"


def package(args):
    mods, release = discover(ROOT)
    repository = os.environ.get("GITHUB_REPOSITORY") or origin_repository(ROOT)
    verify_publisher(release["publisher"], repository, public=args.public_release)
    if args.tag:
        if args.mod:
            raise ValueError("tag verification requires the release set")
        verify_tag(release, args.tag)
    target = output_path(args, mods, release)
    if target.resolve() != target:
        raise ValueError(f"unsafe output path: {target}")
    if target.is_relative_to(args.shipping_refs) or args.shipping_refs.is_relative_to(target):
        raise ValueError("package output and reference snapshot must be separate")
    target.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix="dojinshi-package-") as source, TemporaryDirectory(
        prefix=".dojinshi-stage-", dir=target.parent
    ) as staging:
        source_root = Path(source).resolve(strict=True)
        copy_sources(ROOT, source_root)
        stage = Path(staging) / "assets"
        stage.mkdir()
        make_assets(source_root, args.shipping_refs, stage, mods, release, args.mod)
        publish(stage, target)
    label = "Private dry-run assets" if release["publisher"]["dryRun"] else "Release assets"
    print(f"{label}: {target}")


def main():
    try:
        package(parse_args())
    except (OSError, ValueError, KeyError, TypeError, IndexError, struct.error, BadZipFile, subprocess.SubprocessError) as error:
        print(f"Packaging failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())

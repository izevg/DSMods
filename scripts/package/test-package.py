#!/usr/bin/env python3
"""Exercise package layout without refs and rebuild the release set twice with refs."""

import argparse
import io
import json
import os
from pathlib import Path
import shutil
import stat
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile, ZipInfo

from archives import (
    TIMESTAMP, checksums, digest, install_into, manifest_path, publish, read_zip, sidecar_name, validate_paths,
    zip_name,
)
from descriptors import discover, load_json, verify_publisher
from package_mods import ROOT, AssetStageContext, copy_sources, make_assets, stage_assets

MODS, RELEASE = discover(ROOT)
GAME = load_json(ROOT / "build/shipping-refs.lock.json")


def versioned_archive(folder, name):
    version = MODS[name]["version"] if name in MODS else RELEASE["version"]
    return folder / zip_name(name, version)


def asset_bytes(folder):
    return {path.name: path.read_bytes() for path in folder.iterdir()}


def fake_dlls():
    return {
        name: {
            f"{mod['installDirectory']}/{dll}": f"synthetic DLL: {dll}\n".encode()
            for dll in mod["dlls"]
        }
        for name, mod in MODS.items()
    }


def verify_install(root, installed, expected):
    paths = {
        item["path"]: item["sha256"]
        for package in installed.values()
        for item in package["files"]
    }
    if set(installed) != set(expected):
        raise ValueError("unexpected installed package set")
    for name, package in installed.items():
        if any(dep not in installed for dep in MODS[name]["minimums"]):
            raise ValueError(f"missing dependency for {name}")
        if (root / manifest_path(name)).read_bytes() != expected[name]:
            raise ValueError(f"unexpected manifest bytes: {name}")
    verify_dlls(root, paths)


def verify_dlls(root, paths):
    for path, sha in paths.items():
        if digest((root / path).read_bytes()) != sha:
            raise ValueError(f"stale mixed DLL: {path}")
    owned_by_basename = {Path(path).name.casefold(): path for path in paths}
    for dll in (root / "BepInEx/plugins").rglob("*.dll"):
        owner = owned_by_basename.get(dll.name.casefold())
        if owner and dll != root / owner:
            raise ValueError(f"duplicate or misplaced DLL: {dll}")


class PackageLayout(unittest.TestCase):
    def __init__(self, methodName, assets):
        super().__init__(methodName)
        self.assets = assets

    def setUp(self):
        self.temp = TemporaryDirectory(prefix="dojinshi-layout-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.stage = self.root / "stage"
        if self.assets is None:
            self.stage.mkdir()
            context = AssetStageContext(mods=MODS, release=RELEASE, game=GAME, dlls=fake_dlls())
            stage_assets(self.stage, RELEASE["mods"], context, bundle=True)
        else:
            shutil.copytree(self.assets, self.stage)

    def assert_install(self, root, *names):
        expected = {name: (self.stage / sidecar_name(name)).read_bytes() for name in names}
        installed = {file.parent.name: json.loads(file.read_bytes()) for file in root.glob("manifests/*/manifest.json")}
        verify_install(root, installed, expected)

    def extract(self, name, target):
        install_into(target, read_zip(versioned_archive(self.stage, name)))

    def test_base_alone_and_zero_day_requires_base(self):
        base = self.root / "base"
        self.extract("ModsBase", base)
        self.assert_install(base, "ModsBase")
        zero = self.root / "zero"
        self.extract("ZeroDay", zero)
        with self.assertRaisesRegex(ValueError, "missing dependency"):
            self.assert_install(zero, "ZeroDay")

    def test_sequential_install_matches_bundle_and_preserves_neighbor(self):
        sequential = self.root / "sequential"
        neighbor = sequential / "BepInEx/plugins/CustomItems/CustomItems.dll"
        neighbor.parent.mkdir(parents=True)
        neighbor.write_bytes(b"neighbor")
        self.extract("ModsBase", sequential)
        self.extract("ZeroDay", sequential)
        self.assert_install(sequential, *RELEASE["mods"])
        self.assertEqual(neighbor.read_bytes(), b"neighbor")
        bundle = self.root / "bundle"
        self.extract("AllInOne", bundle)
        self.assert_install(bundle, *RELEASE["mods"])
        self.assertEqual(len(list(bundle.rglob("*.dll"))), 4)
        for path in bundle.rglob("*"):
            if path.is_file():
                self.assertEqual(path.read_bytes(), (sequential / path.relative_to(bundle)).read_bytes())

    def test_stale_mixed_copies_and_duplicate_dll(self):
        install = self.root / "mixed"
        self.extract("AllInOne", install)
        path = next(iter(fake_dlls()["ModsBase"]))
        duplicate = install / "BepInEx/plugins" / Path(path).name
        duplicate.write_bytes((install / path).read_bytes())
        with self.assertRaisesRegex(ValueError, "duplicate"):
            self.assert_install(install, *RELEASE["mods"])
        duplicate.unlink()
        (install / path).write_bytes(b"stale")
        with self.assertRaisesRegex(ValueError, "stale mixed"):
            self.assert_install(install, *RELEASE["mods"])

    def test_identical_retry_and_conflicting_byte_overwrite(self):
        target = self.root / "published"
        expected = asset_bytes(self.stage)
        publish(self.stage, target)
        self.stage.mkdir()
        for name, data in expected.items():
            (self.stage / name).write_bytes(data)
        publish(self.stage, target)
        self.assertEqual(asset_bytes(target), expected)
        bad = next(iter(expected))
        (self.stage / bad).write_bytes(b"new bytes")
        with self.assertRaisesRegex(ValueError, "conflicting output bytes"):
            publish(self.stage, target)
        self.assertEqual(asset_bytes(target), expected)

    def test_manifest_sidecars_archive_contract_and_sums(self):
        expected = {"AllInOne": versioned_archive(self.stage, "AllInOne").name}
        for name in RELEASE["mods"]:
            expected[name] = versioned_archive(self.stage, name).name
            archive = read_zip(self.stage / expected[name])
            sidecar = sidecar_name(name)
            self.assertEqual(archive[manifest_path(name)], (self.stage / sidecar).read_bytes())
            self.assertEqual(archive.keys() - {manifest_path(name)}, fake_dlls()[name].keys())
        assets = {*expected.values(), *(sidecar_name(name) for name in RELEASE["mods"])}
        sums = (self.stage / "SHA256SUMS.txt").read_bytes()
        self.assertEqual(set(asset_bytes(self.stage)), {*assets, "SHA256SUMS.txt"})
        self.assertEqual(sums, checksums(self.stage, assets))
        for archive in expected.values():
            with ZipFile(self.stage / archive) as zip_file:
                self.assertEqual(zip_file.namelist(), sorted(zip_file.namelist()))
                self.assertTrue(all(item.date_time == TIMESTAMP for item in zip_file.infolist()))

    def test_unsafe_zip_entries(self):
        for names in (
            ["/file"], ["C:/file"], ["//server/file"], ["\\\\server\\file"], ["a/../file"],
            ["a/Thing", "A/Other"], ["file", "file"], ["file", "file/nested"], ["file."], ["file "],
        ):
            with self.subTest(names=names), self.assertRaises(ValueError):
                validate_paths(names)
        data = io.BytesIO()
        with ZipFile(data, "w") as archive:
            info = ZipInfo("link")
            info.create_system = 3
            info.external_attr = (stat.S_IFLNK | 0o777) << 16
            archive.writestr(info, "target")
        with self.assertRaisesRegex(ValueError, "non-regular"):
            read_zip(data)

    def test_public_release_rejects_dry_run_and_repository_mismatch(self):
        identity = {
            "dryRun": True,
            "namespace": "PrivateDryRun",
            "repository": "private-dry-run/dojinshi-shop-mods",
            "websiteUrl": "https://example.invalid/private-dry-run/dojinshi-shop-mods",
        }
        with self.assertRaisesRegex(ValueError, "unresolved private dry-run"):
            verify_publisher(identity, "", public=True)
        identity.update(
            dryRun=False, namespace="Publisher", repository="publisher/mods",
            websiteUrl="https://github.com/publisher/mods",
        )
        verify_publisher(identity, "publisher/mods", public=True)
        with self.assertRaisesRegex(ValueError, "repository mismatch"):
            verify_publisher(identity, "other/mods", public=True)
        if RELEASE["publisher"]["dryRun"]:
            result = subprocess.run(
                [
                    sys.executable, "-B", str(ROOT / "scripts/package/package_mods.py"), "--release-set",
                    "--public-release", "--shipping-refs", str(self.root / "missing"),
                ],
                capture_output=True, text=True, check=False,
            )
            self.assertEqual(result.returncode, 1)
            self.assertIn("unresolved private dry-run publisher identity", result.stderr)


def clean_build(parent, label, stamp, refs):
    source = parent / label / "source"
    output = parent / label / "assets"
    copy_sources(ROOT, source)
    for file in source.rglob("*"):
        if file.is_file():
            os.utime(file, (stamp, stamp))
    output.mkdir()
    make_assets(source, refs, output, MODS, RELEASE, None)
    return output


def verify_reproducible(refs):
    with TemporaryDirectory(prefix="dojinshi-repro-") as work:
        root = Path(work).resolve()
        first = clean_build(root, "first", 1_000_000_000, refs)
        second = clean_build(root, "second-distinct", 1_700_000_000, refs)
        for name in (*RELEASE["mods"], "AllInOne"):
            if read_zip(versioned_archive(first, name)) != read_zip(versioned_archive(second, name)):
                raise ValueError(f"non-reproducible DLL or embedded manifest: {name}")
        if asset_bytes(first) != asset_bytes(second):
            raise ValueError("non-reproducible ZIP, sidecar or checksum list")
        print("Reproducibility verified: two clean roots and source timestamps, 4 DLLs and 6 assets match byte for byte.")
        return run_layout(first)


def run_layout(assets=None):
    print(f"Package layout fixtures: {'built release assets' if assets else 'synthetic DLLs'}.", flush=True)
    methods = unittest.defaultTestLoader.getTestCaseNames(PackageLayout)
    suite = unittest.TestSuite(PackageLayout(method, assets) for method in methods)
    return unittest.TextTestRunner(verbosity=2).run(suite).wasSuccessful()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--shipping-refs", type=Path)
    args = parser.parse_args()
    if not run_layout():
        return 1
    if args.shipping_refs:
        return 0 if verify_reproducible(args.shipping_refs) else 1
    return 0


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Retrieve the private CI snapshot into a fresh runner directory."""

import importlib
import os
from pathlib import Path, PurePosixPath
import shutil
import stat
import sys
from tempfile import TemporaryFile
from urllib.parse import urlsplit
from urllib.request import build_opener, HTTPRedirectHandler, Request
from zipfile import ZipFile

refs = importlib.import_module("verify-shipping-refs")


class HTTPSRedirectHandler(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        destination = urlsplit(newurl)
        if destination.scheme != "https":
            raise ValueError("snapshot redirect must use HTTPS")
        redirect = super().redirect_request(req, fp, code, msg, headers, newurl)
        if destination.hostname != urlsplit(req.full_url).hostname:
            redirect.remove_header("Authorization")
            redirect.remove_header("Accept")
        return redirect


def snapshot_request(url):
    request = Request(url)
    token = os.environ.get("SHIPPING_REFS_TOKEN", "").strip()
    if token:
        request.add_header("Authorization", f"Bearer {token}")
        request.add_header("X-GitHub-Api-Version", "2022-11-28")
        request.add_header("User-Agent", "DSMods-CI")
    if urlsplit(url).hostname == "api.github.com":
        request.add_header("Accept", "application/octet-stream")
    return request


def write_locked_member(archive, info, target, entry):
    mode = stat.S_IFMT(info.external_attr >> 16)
    if mode not in (0, stat.S_IFREG) or info.external_attr & 0x10:
        raise ValueError("non-regular snapshot ZIP member")
    name = info.orig_filename
    data = archive.read(info)
    refs.verify_file(data, name, entry)
    dest = target / name
    dest.parent.mkdir(parents=True, exist_ok=True)
    dest.write_bytes(data)


def extract_locked(snapshot, target, entries):
    names = set()
    allowed = entries.keys() | {
        str(parent) + "/"
        for name in entries
        for parent in PurePosixPath(name).parents
        if str(parent) != "."
    }
    with ZipFile(snapshot) as archive:
        for info in archive.infolist():
            name = info.orig_filename
            if name in names or name not in allowed:
                raise ValueError("unexpected snapshot ZIP member")
            names.add(name)
            if name in entries:
                write_locked_member(archive, info, target, entries[name])
    refs.verify_snapshot(target, entries)


def fetch(url, target):
    if urlsplit(url).scheme != "https":
        raise ValueError("snapshot URL must use HTTPS")
    target.mkdir(mode=0o700)
    try:
        opener = build_opener(HTTPSRedirectHandler())
        with opener.open(snapshot_request(url), timeout=120) as response, TemporaryFile() as snapshot:
            shutil.copyfileobj(response, snapshot)
            extract_locked(snapshot, target, refs.load_lock())
    except Exception:
        shutil.rmtree(target)
        raise


def snapshot_target(path):
    path = path.absolute()
    if path.name in {"", ".."}:
        raise ValueError("expected a fresh snapshot directory name")
    # Inspect the supplied spelling before resolve can follow a symlink or junction.
    refs.check_components(path.parent, canonical=False)
    parent = path.parent.resolve(strict=True)
    refs.check_components(parent)
    return parent / path.name


def main():
    try:
        target = snapshot_target(Path(sys.argv[1]))
        fetch(os.environ["SHIPPING_REFS_URL"], target)
    except Exception as error:
        # urllib errors can include the signed URL. Only report the exception type.
        print(f"Private snapshot fetch or verification failed ({type(error).__name__}).", file=sys.stderr)
        return 1
    print(target)
    return 0


if __name__ == "__main__":
    sys.exit(main())

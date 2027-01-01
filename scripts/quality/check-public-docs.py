#!/usr/bin/env python3
"""Check tracked public Markdown and the release identity."""

import argparse
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import unquote, urlsplit

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "package"))
from archives import zip_name
from descriptors import discover, load_json, origin_repository, verify_publisher, verify_tag

PROHIBITED = {
    "em dash": re.compile("\u2014"),
    "workstation path": re.compile(r"/home/|[a-z]:[\\/]Users[\\/]", re.I),
    "legacy GUID": re.compile(r"\bcom\.dojinshishop\.fixes\b", re.I),
    "filler": re.compile(
        r"\b(?:game[- ]changer|cutting[- ]edge|seamlessly|unlock the power|delve into|"
        r"in today.s fast-paced world|leverage (?:the power|cutting-edge)|elevate your experience)\b",
        re.I,
    ),
    "emoji": re.compile(
        "[\U0001f000-\U0001faff\u2600-\u27bf\u231a\u231b\u23e9-\u23f3\u23f8-\u23fa"
        "\u24c2\u2b05-\u2b07\u2b1b\u2b1c\u2b50\u2b55\u3030\u303d\u3297\u3299\ufe0f\u20e3]"
    ),
}
ASSET = re.compile(r"\b(?:DojinshiShop-[\w-]+-v(?:\*|[\w.-]+)|BepInEx_win_x64_[\w.-]+)\.zip\b")
MOD_VERSION = re.compile(r"(?<=-v)[0-9]+(?:\.[0-9]+){2}(?=\.zip$)")
LINK = re.compile(r"\]\(\s*(?:<([^>\n]+)>|([^\s)]+))|^\s*\[[^]]+\]:\s*(?:<([^>\n]+)>|(\S+))", re.M)
FENCED = re.compile(r"^ {0,3}(?:~~~+|```+).*?\n.*?^ {0,3}(?:~~~+|```+)[ \t]*$", re.M | re.S)
HEADING = re.compile(r"^ {0,3}#{1,6}[ \t]+(.+?)[ \t]*#*[ \t]*$", re.M)
PLACEHOLDER = re.compile(r"example\.(?:invalid|com|org)|private[- ]dry[- ]run/|PrivateDryRun|\bYOUR[-_]ORG\b", re.I)


def files(root):
    paths = subprocess.check_output(
        ["git", "ls-files", "-z", "--", "docs/*.md"], cwd=root
    ).decode("utf-8").split("\0")
    return [root / "README.md", *(root / name for name in paths if name)]


def release_assets(root, mods):
    game = load_json(root / "build/shipping-refs.lock.json")
    return {
        *(zip_name(name, "*") for name in (*mods, "AllInOne")),
        f"BepInEx_win_x64_{game['loaderVersion']}.zip",
    }


def anchors(target):
    found = set()
    for heading in HEADING.findall(FENCED.sub("", target.read_text(encoding="utf-8"))):
        slug = re.sub(r"[^\w -]", "", heading.lower()).replace(" ", "-")
        anchor = slug
        suffix = 1
        while anchor in found:
            anchor = f"{slug}-{suffix}"
            suffix += 1
        found.add(anchor)
    return found


def link_problem(root, source, link):
    url = urlsplit(link)
    if url.scheme or url.netloc:
        return None
    relative = unquote(url.path)
    target = (source.parent / relative).resolve() if relative else source
    if relative.startswith("/") or not target.is_relative_to(root) or not target.exists():
        return f"broken relative link: {link}"
    if url.fragment and target.suffix == ".md" and unquote(url.fragment) not in anchors(target):
        return f"missing Markdown anchor: {link}"
    return None


def style_problems(text, public):
    rules = {**PROHIBITED, "publisher placeholder": PLACEHOLDER} if public else PROHIBITED
    for label, pattern in rules.items():
        for match in pattern.finditer(text):
            yield f"line {text.count(chr(10), 0, match.start()) + 1}: {label}"


def asset_problems(text, assets, readme, player_guide):
    found = set(ASSET.findall(text))
    if not player_guide:
        # Architecture documents can describe the artifacts of a specific release.
        found = {MOD_VERSION.sub("*", name) for name in found}
    for name in sorted(found - assets):
        yield f"unexpected release asset: {name}"
    if readme:
        for name in sorted(assets - found):
            yield f"missing quick install asset: {name}"


def inspect(root, path, assets, public):
    text = path.read_text(encoding="utf-8")
    readme = path == root / "README.md"
    yield from style_problems(text, public)
    yield from asset_problems(text, assets, readme, readme or path.is_relative_to(root / "docs/install"))
    for match in LINK.finditer(FENCED.sub("", text)):
        link = next(value for value in match.groups() if value is not None)
        if problem := link_problem(root, path, link):
            yield problem


def validate(root, *, public=False, repository="", tag=None):
    mods, release = discover(root)
    if public:
        verify_publisher(release["publisher"], repository or origin_repository(root), public=True)
    if tag is not None:
        verify_tag(release, tag)
    assets = release_assets(root, mods)
    paths = files(root)
    problems = [
        f"{path.relative_to(root)}: {problem}"
        for path in paths
        for problem in inspect(root, path, assets, public)
    ]
    for problem in problems:
        print(problem, file=sys.stderr)
    print(f"Public docs: {len(paths)} files checked, {len(problems)} violations.")
    return bool(problems)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--public-release", action="store_true")
    parser.add_argument("--repository", default="")
    parser.add_argument("--tag")
    args = parser.parse_args()
    try:
        return validate(args.root.resolve(), public=args.public_release, repository=args.repository, tag=args.tag)
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        print(f"Public docs check failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Require specific, documented analyzer exceptions and bounded pragmas."""

import re
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
DIAGNOSTIC = re.compile(r"\b(?:[A-Z]+[0-9]{3,}|[0-9]{4})\b")
PRAGMA = re.compile(r"^\s*#[^\S\r\n]*pragma\s+warning\s+(disable|restore)\b(.*)$")
DISABLED = re.compile(r"^\s*([^=]+?)\s*=\s*(none|silent|false)\s*(?:[;#].*)?$", re.I)
# Existing SDK naming/design and style exclusions. The Wave 1 dead-code and
# length diagnostics are deliberately absent from this fixed list.
LEGACY = {
    "CA1034", "CA1062", "CA1303", "CA1305", "CA1307", "CA1310", "CA1515",
    "CA1707", "CA1716", "CA1861", "CA2007", "CA2243", "CA5394", "IDE0040",
    "IDE0055", "IDE0130", "MA0004", "MA0016", "MA0048", "MA0074", "MA0076",
    "RCS1090", "RCS1118", "RCS1194",
}
BUILD_SUPPRESSIONS = {"nowarn", "warningsnotaserrors"}
BUILD_SWITCHES = {
    "runcodeanalysis", "runanalyzers", "runanalyzersduringbuild",
    "enforcecodestyleinbuild", "treatwarningsaserrors",
}


def parse_pragma(line):
    match = PRAGMA.fullmatch(line.partition("//")[0])
    if match is None:
        return None
    operation, raw = match.groups()
    identifiers = [token.strip() for token in raw.split(",")]
    if not all(DIAGNOSTIC.fullmatch(token) for token in identifiers):
        return operation, set(), "specify individual diagnostic IDs in each pragma"
    unique = set(identifiers)
    if len(unique) != len(identifiers):
        return operation, set(), "duplicate diagnostic IDs in pragma"
    return operation, unique, None


def check_pragmas(lines):
    active = {}
    previous = ""
    for index, line in enumerate(lines, 1):
        pragma = parse_pragma(line)
        if pragma is not None:
            operation, identifiers, error = pragma
            if error is not None:
                yield index, error
            elif operation == "disable":
                yield from disable(active, identifiers, index, previous)
            else:
                yield from restore(active, identifiers, index)
        previous = line
    for diagnostic, index in sorted(active.items()):
        yield index, f"unbounded disable for {diagnostic}"


def disable(active, identifiers, index, previous):
    if not previous.strip().startswith("// Reason: "):
        yield index, "document the exact ABI or compatibility requirement above the pragma"
    for diagnostic in sorted(identifiers):
        if diagnostic in active:
            yield index, f"duplicate disable for {diagnostic}"
        else:
            active[diagnostic] = index


def restore(active, identifiers, index):
    for diagnostic in sorted(identifiers):
        if active.pop(diagnostic, None) is None:
            yield index, f"restore without a matching disable for {diagnostic}"


def check_source(content):
    yield from check_pragmas(content.splitlines())
    for match in re.finditer(r"(?s)\[\s*(?:(assembly|module)\s*:\s*)?[\w.]*SuppressMessage(?:Attribute)?\s*\((.*?)\)\s*\]", content):
        scope, arguments = match.groups()
        line = content.count("\n", 0, match.start()) + 1
        if not DIAGNOSTIC.search(arguments) or not re.search(r'Justification\s*=\s*"[^"]{12,}"', arguments):
            yield line, "give the diagnostic ID and a specific suppression justification"
        if scope and not (
            'Scope = "member"' in arguments and re.search(r'Target\s*=\s*"~[MPFE]:[^"*]+"', arguments)
        ):
            yield line, "assembly/module suppressions must name one fully qualified member"


def check_msbuild(content):
    for node in ET.fromstring(content).iter():
        name = node.tag.casefold()
        value = (node.text or "").strip().casefold()
        if name in BUILD_SUPPRESSIONS or name in BUILD_SWITCHES and value == "false":
            yield 1, f"blanket build suppression via {node.tag}"


def check_editorconfig(path, content):
    for index, line in enumerate(content.splitlines(), 1):
        match = DISABLED.match(line)
        if match is None:
            continue
        key = match[1]
        if not key.startswith(("dotnet_diagnostic", "dotnet_analyzer_diagnostic")):
            continue
        allowed = re.fullmatch(r"dotnet_diagnostic\.([A-Z]+\d+)\.severity", key)
        if allowed is None or allowed[1] not in LEGACY or path != ROOT / ".editorconfig":
            yield index, f"blanket analyzer suppression via {key}"


def checkout_findings():
    paths = subprocess.check_output(
        ["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
        cwd=ROOT,
    ).decode().split("\0")
    for name in sorted(set(paths) - {""}):
        path = ROOT / name
        if not path.is_file():
            continue
        if path.suffix == ".cs":
            findings = check_source(path.read_text(encoding="utf-8-sig"))
        elif path.name in (".editorconfig", ".globalconfig"):
            findings = check_editorconfig(path, path.read_text(encoding="utf-8-sig"))
        elif path.suffix in (".props", ".targets", ".csproj"):
            findings = check_msbuild(path.read_text(encoding="utf-8-sig"))
        else:
            continue
        yield from ((name, *item) for item in findings)


def main():
    try:
        findings = sorted(checkout_findings())
    except (OSError, ValueError, ET.ParseError, subprocess.CalledProcessError) as error:
        print(f"Analyzer policy scan failed: {error}", file=sys.stderr)
        return 2
    for path, line, reason in findings:
        print(f"{path}:{line}: {reason}")
    print(f"Analyzer policy: {len(findings)} violations.")
    return 1 if findings else 0


if __name__ == "__main__":
    sys.exit(main())

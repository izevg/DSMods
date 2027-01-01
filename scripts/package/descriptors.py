"""Discover and validate the package and publisher identities."""

import json
from pathlib import Path
import re
import subprocess
from xml.etree import ElementTree


def load_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def versions(root):
    group = ElementTree.parse(root / "build/version.props").getroot().find("PropertyGroup")
    values = {node.tag: node.text for node in group}
    for name, value in values.items():
        if not re.fullmatch(r"(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}", value or ""):
            raise ValueError(f"invalid release version property: {name}")
    return values


def safe_parts(name):
    parts = name.split("/")
    for part in parts:
        if not re.fullmatch(r"[A-Za-z0-9_][A-Za-z0-9._-]*", part) or part.endswith("."):
            raise ValueError(f"unsafe package path: {name!r}")
        if re.fullmatch(r"CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]", part.split(".")[0], re.I):
            raise ValueError(f"reserved package path: {name!r}")
    return parts


def contained_file(root, name, owner):
    path = root.joinpath(*safe_parts(name))
    if not path.is_relative_to(owner) or path.resolve(strict=True) != path or not path.is_file():
        raise ValueError(f"expected a contained regular file: {name}")
    return path


def descriptor(root, path, props):
    owner = path.parent.parent
    contained_file(root, path.relative_to(root).as_posix(), owner)
    mod = load_json(path)
    name = mod["id"]
    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", name) or name != owner.name:
        raise ValueError(f"invalid package ID: {name}")
    if not re.fullmatch(r"com\.dojinshishop\.[a-z0-9]+", mod["guid"]):
        raise ValueError(f"invalid plugin GUID for {name}")
    project = contained_file(root, mod["project"], owner)
    validate_layout(mod, project)
    if "profile" in mod:
        contained_file(root, mod["profile"], root / "scripts/smoke/profiles")
    mod["version"] = props[mod["versionProperty"]]
    mod["minimums"] = {dep: props[prop] for dep, prop in mod["dependencies"].items()}
    return mod


def validate_layout(mod, project):
    stem = f"DojinshiShop.{mod['id']}"
    if mod["installDirectory"] != f"BepInEx/plugins/{stem}":
        raise ValueError(f"invalid install directory for {mod['id']}")
    if project.suffix != ".csproj" or project.stem not in {stem, f"{stem}.Runtime"}:
        raise ValueError(f"invalid entry project for {mod['id']}")
    if sorted(mod["dlls"]) != sorted((f"{stem}.Domain.dll", f"{project.stem}.dll")):
        raise ValueError(f"unexpected DLL ownership for {mod['id']}")


def check_unique(mods, field):
    values = [mod[field].casefold() for mod in mods]
    if len(values) != len(set(values)):
        raise ValueError(f"duplicate package {field}")


def dependency_order(mods, selected):
    order = {}

    def visit(name, ancestors):
        if name in ancestors:
            raise ValueError(f"package dependency cycle at {name}")
        if name in order:
            return
        mod = mods[name]
        for dependency in mod["minimums"]:
            visit(dependency, ancestors | {name})
        order[name] = mod

    for name in selected:
        visit(name, set())
    return order


def version_tuple(version):
    return tuple(map(int, version.split(".")))


def validate_dependencies(mods):
    dependency_order(mods, mods)
    for mod in mods.values():
        for dep, minimum in mod["minimums"].items():
            if version_tuple(mods[dep]["version"]) < version_tuple(minimum):
                raise ValueError(f"{mod['id']} requires {dep} >= {minimum}")


def discover(root):
    props = versions(root)
    paths = [root / "src/ModsBase/Package/release.json", *sorted(root.glob("src/Mods/*/Package/release.json"))]
    mods = [descriptor(root, path, props) for path in paths]
    for field in ("id", "guid", "installDirectory", "project", "versionProperty"):
        check_unique(mods, field)
    by_id = {mod["id"]: mod for mod in mods}
    validate_dependencies(by_id)
    release = load_json(root / "build/release-set.json")
    validate_release(release, by_id)
    release["version"] = props[release["versionProperty"]]
    return by_id, release


def validate_release(release, mods):
    if release["schemaVersion"] != 1 or release["versionProperty"] != "BundleVersion":
        raise ValueError("invalid release set schema or version property")
    selected = release["mods"]
    if list(dependency_order(mods, selected)) != selected:
        raise ValueError("release set must include each dependency first and each package once")
    if not selected or "AllInOne" in mods:
        raise ValueError("empty release set or reserved bundle ID")


def origin_repository(root):
    origin = subprocess.run(
        ["git", "remote", "get-url", "origin"], cwd=root, capture_output=True, text=True, check=False
    ).stdout.strip()
    match = re.fullmatch(r"(?:https://github\.com/|git@github\.com:)([\w.-]+/[\w.-]+?)(?:\.git)?", origin)
    return match[1] if match else ""


def verify_publisher(publisher, repository, *, public=False):
    namespace = publisher["namespace"]
    slug = publisher["repository"]
    url = publisher["websiteUrl"]
    if not re.fullmatch(r"[A-Za-z0-9_]+", namespace):
        raise ValueError("invalid publisher namespace")
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", slug):
        raise ValueError("invalid publisher repository")
    if publisher["dryRun"] is True and not public:
        if not url.startswith("https://example.invalid/private-dry-run/"):
            raise ValueError("dry-run publisher must use the reserved website")
        return
    validate_public_identity(publisher, repository)


def validate_public_identity(publisher, repository):
    slug = publisher["repository"]
    if publisher["dryRun"] is not False or any(
        marker in f"{slug}/{publisher['namespace']}".casefold()
        for marker in ("dry-run", "dryrun", "placeholder", "example", "changeme", "your-org", "your_org")
    ):
        raise ValueError("unresolved private dry-run publisher identity")
    if publisher["namespace"].casefold() in {"tbd", "todo", "unknown", "unset"}:
        raise ValueError("unresolved publisher namespace")
    if publisher["websiteUrl"] != f"https://github.com/{slug}":
        raise ValueError("publisher website must match the confirmed GitHub repository")
    if slug.casefold() != repository.casefold():
        raise ValueError(f"publisher repository mismatch: expected {slug}, found {repository or '(none)'}")


def verify_tag(release, tag):
    if tag != f"v{release['version']}":
        raise ValueError(f"expected release set tag v{release['version']}")

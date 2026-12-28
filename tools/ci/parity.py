#!/usr/bin/env python3
"""Hollow Knight and Silksong must have the same features before anything is published.

docs/parity.json lists every feature with the source files that make it. A feature is
settled in one of two ways:

  * "verified": what was seen in each of the two games, on a device or in a test; or
  * "only_in":  the one game that has it, with the reason why the other has nothing like
                it, and what was looked at there.

There is no third way: a feature that is missing, planned or half done keeps the check
red, and so does an entry in "open". Every settled feature carries a digest of its
source files. Changing one of them makes the evidence stale, and a source file that no
feature names is an error, so a new feature cannot be forgotten.

  parity.py check            exits 1 and lists what is not settled
  parity.py settle ID ...    writes the digest of a feature after it was verified again

release.yml runs the check and publishes nothing when it fails.
"""
import argparse
import fnmatch
import hashlib
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
RECORD = pathlib.PurePosixPath("docs/parity.json")
GAMES = ("hollow-knight", "silksong")

# Everything that makes a feature of the app or of a ported game.
SOURCES = (
    "tools/hollow-knight-patches/src/**/*.cs",
    "tools/hollow-knight-patches/entrypoints.json",
    "tools/silksong-patches/src/**/*.cs",
    "tools/silksong-patches/entrypoints.json",
    "tools/shared-patches/src/**/*.cs",
    "tools/mod-weaver/*.cs",
    "tools/bundle-surgery/*.cs",
    "src/SilksongLauncher.Launcher/app/src/main/AndroidManifest.xml",
    "src/SilksongLauncher.Launcher/app/src/main/kotlin/**/*.kt",
    "src/SilksongLauncher.Launcher/app/src/main/res/layout/*.xml",
)
MINIMUM_TEXT = 20
FIELDS = {"id", "name", "sources", "verified", "only_in", "reason", "looked_at", "open", "digest"}


def source_files(root):
    found = set()
    for pattern in SOURCES:
        found.update(path.relative_to(root).as_posix() for path in root.glob(pattern) if path.is_file())
    return sorted(found)


def matching(files, patterns):
    """fnmatch's * also crosses folders, which is what "everything below" means here."""
    return [name for name in files if any(fnmatch.fnmatchcase(name, pattern) for pattern in patterns)]


def digest(root, names):
    total = hashlib.sha256()
    for name in names:
        content = (root / name).read_bytes().replace(b"\r\n", b"\n")
        total.update(name.encode() + b"\0" + hashlib.sha256(content).digest())
    return total.hexdigest()


def _said(value):
    return isinstance(value, str) and len(value.strip()) >= MINIMUM_TEXT


def feature_problems(root, files, feature):
    problems = []
    unknown = set(feature) - FIELDS
    if unknown:
        problems.append("unknown field " + ", ".join(sorted(unknown)))
    if not feature.get("name"):
        problems.append("has no name")
    if feature.get("open"):
        problems.append("still open: " + "; ".join(map(str, feature["open"])))

    if "only_in" in feature:
        if feature["only_in"] not in GAMES:
            problems.append("only_in names no game")
        if "verified" in feature:
            problems.append("is both verified in the two games and only in one")
        for field in ("reason", "looked_at"):
            if not _said(feature.get(field)):
                problems.append(f"does not say {field.replace('_', ' ')}")
    else:
        verified = feature.get("verified") or {}
        for game in GAMES:
            if not _said(verified.get(game)):
                problems.append(f"is not verified in {game}")
        for game in set(verified) - set(GAMES):
            problems.append(f"names an unknown game: {game}")

    patterns = feature.get("sources") or []
    names = matching(files, patterns)
    for pattern in patterns:
        if not matching(files, [pattern]):
            problems.append(f"names no source file with {pattern}")
    if not names:
        problems.append("names no source files")
    elif feature.get("digest") != digest(root, names):
        problems.append("its source changed since it was verified" if feature.get("digest") else "was never settled")
    return problems


def problems(root, record):
    files = source_files(root)
    found, seen, covered = [], set(), set()
    features = record.get("features") or []
    if not features:
        found.append("the record lists no features")
    for feature in features:
        name = feature.get("id") or "?"
        if name in seen or name == "?":
            found.append(f"{name}: missing or repeated id")
        seen.add(name)
        found += [f"{name}: {problem}" for problem in feature_problems(root, files, feature)]
        covered.update(matching(files, feature.get("sources") or []))
    found += [f"{name}: belongs to no feature" for name in files if name not in covered]
    return found


def load(root):
    return json.loads((root / RECORD).read_text(encoding="utf-8"))


def settle(root, ids):
    record, files = load(root), source_files(root)
    features = {feature["id"]: feature for feature in record["features"]}
    for name in ids:
        if name not in features:
            raise SystemExit(f"no such feature: {name}")
        feature = features[name]
        feature["digest"] = digest(root, matching(files, feature["sources"]))
        left = feature_problems(root, files, feature)
        if left:
            raise SystemExit(f"{name}: " + "; ".join(left))
    text = json.dumps(record, indent=2, ensure_ascii=False) + "\n"
    (root / RECORD).write_bytes(text.encode("utf-8"))


ATTRIBUTE = re.compile(r"\[RuntimeInitializeOnLoadMethod\([^]]*\)\]\s*(?:\[[^]]*\]\s*)*(?:\w+\s+)*?void\s+(\w+)\s*\(")
CLASS = re.compile(r"^([ \t]*)(?:[\w]+\s+)*class\s+(\w+)", re.MULTILINE)


def startup_methods(root, game):
    """(class, method) of every method the game's own sources ask Unity to call at the start."""
    found = set()
    for folder in (f"tools/{game}-patches/src", "tools/shared-patches/src"):
        for path in sorted((root / folder).rglob("*.cs")):
            text = path.read_text(encoding="utf-8-sig")
            for match in ATTRIBUTE.finditer(text):
                # The class around it: the last one that is indented less than the method.
                line = text.rfind("\n", 0, match.start()) + 1
                depth = match.start() - line
                around = [name for indent, name in CLASS.findall(text, 0, match.start()) if len(indent) < depth]
                found.add((around[-1] if around else "?", match.group(1)))
    return found


def main(arguments=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("check")
    commands.add_parser("settle").add_argument("ids", nargs="+")
    options = parser.parse_args(arguments)
    if options.command == "settle":
        settle(ROOT, options.ids)
        return 0
    try:
        found = problems(ROOT, load(ROOT))
    except (OSError, ValueError, AttributeError, TypeError) as error:
        found = [f"{RECORD} cannot be read: {error}"]
    for problem in found:
        print(problem, file=sys.stderr)
    print(f"parity: {len(found)} problem(s)" if found else "parity: every feature is settled in both games")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main())

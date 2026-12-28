#!/usr/bin/env python3
"""Hollow Knight and Silksong must have the same features before anything is published.

docs/parity.json lists every feature with the files that make it, and under "checks" each
behaviour that can work or fail on its own. A check is settled in one of two ways:

  * "verified": for each of the two games what was seen, the commit of the build it was seen
                in, and the version of the game; or
  * "only_in":  the one game that has it, with the reason why the other has nothing like it,
                and what was looked at in the current version of the other game.

There is no third way: a behaviour that is missing, planned or half done keeps the check red.
What was seen counts for the files as they were in that build. When one of the feature's
files is different now, it has to be seen again, or someone who read the change says for
that check why it cannot matter ("still_holds", which ends with the next change).

Nothing can be left out: every tracked file that ends up in the app belongs to a feature, and
every row of the Mods menus and every test command to a check. A row that both games have
offers the same values in both.

  parity.py check                             exits 1 and lists what is not settled
  parity.py seen GAME COMMIT < lines          enters what was seen; a line is "feature/check: text"
  parity.py still-holds REASON ID ...         the files changed, but not what these checks say

release.yml runs the check and publishes nothing when it fails.
"""
import argparse
import fnmatch
import hashlib
import json
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
RECORD = pathlib.PurePosixPath("docs/parity.json")
GAMES = ("hollow-knight", "silksong")

# Tracked files that never reach a player. Everything else has to be named by a feature.
NOT_SHIPPED = (
    "docs/*", ".github/*", "*.md", ".gitattributes", "*.gitignore", "LICENSE", "Makefile", "VERSION", "signing/*",
    "tools/ci/*", "tools/*-tests/*", "tools/*/tests/*", "src/SilksongLauncher.Launcher/app/src/test/*",
    "src/SilksongLauncher.Launcher/emulator-test-app/*", "tools/android-validation/*", "tools/emulator/*",
    "tools/collectibles/*", "tools/skin-census/*", "tools/title-logos/*",   # generators; what they made is source
    "tools/*/check.ps1", "tools/*/test.ps1", "tools/bepinex-shim/package-manifest.ps1",
    "tools/docker/compose.yaml", "tools/depot-to-apk/dev.sh",
)
MOD_ROWS = {
    "hollow-knight": "tools/hollow-knight-patches/src/mods/HollowKnightTweakAdapter.cs",
    "silksong": "tools/silksong-patches/src/mods/SilksongTweakAdapter.cs",
}
COMMANDS = {
    "hollow-knight": "tools/hollow-knight-patches/src/dualsouls/HKDualScreen.Commands.cs",
    "silksong": "tools/silksong-patches/src/dualscreen/DualScreenV2.Commands.cs",
}
MINIMUM_TEXT = 20
FEATURE_FIELDS = {"id", "name", "sources", "checks"}
CHECK_FIELDS = {"id", "name", "rows", "commands", "verified", "only_in", "reason", "looked_at", "still_holds"}


# ── files ────────────────────────────────────────────────────────────────────

def git(root, *arguments, given=None):
    return subprocess.run(["git", "-c", "safe.directory=*", "-C", str(root), *arguments], input=given,
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=True).stdout.decode("utf-8")


def shipped(name):
    return not any(fnmatch.fnmatchcase(name, pattern) for pattern in NOT_SHIPPED)


def files_now(root):
    """{name: content id} of the tracked files as they are in the folder, committed or not."""
    names = [name for name in git(root, "ls-files", "-z").split("\0") if name and shipped(name) and (root / name).is_file()]
    if not names:
        return {}
    ids = git(root, "hash-object", "--stdin-paths", given="\n".join(names).encode("utf-8") + b"\n").split()
    return dict(zip(names, ids))


def files_at(root, commit):
    """The same for a commit, or None when this repository does not have it."""
    try:
        listing = git(root, "ls-tree", "-r", "-z", "--full-tree", commit + "^{commit}")
    except subprocess.CalledProcessError:
        return None
    entries = (line.split("\t", 1) for line in listing.split("\0") if line)
    return {name: about.split()[2] for about, name in entries if shipped(name)}


def matching(names, patterns):
    """fnmatch's * also crosses folders, which is what "everything below" means here."""
    return [name for name in names if any(fnmatch.fnmatchcase(name, pattern) for pattern in patterns)]


def chosen(files, patterns):
    return {name: files[name] for name in matching(files, patterns)}


def digest(files):
    total = hashlib.sha256()
    for name in sorted(files):
        total.update(f"{name}\0{files[name]}\n".encode("utf-8"))
    return total.hexdigest()


# ── what the games offer ─────────────────────────────────────────────────────

ROW = re.compile(r'\b(?:Row|Cheat)\(\s*"(\w+)",\s*(?:"\w+",\s*)?TweakControlKind\.\w+,((?:\s*"(?:[^"\\]|\\.)*"\s*,?)+)\)')
COMMAND = re.compile(r'^            case "([\w-]+)":', re.MULTILINE)


def mod_rows(root, game):
    """{row: its values} of the game's Mods menu."""
    path = root / MOD_ROWS[game]
    if not path.is_file():
        return {}
    text = path.read_text(encoding="utf-8-sig")
    # After the group, the title, the description and the default.
    return {row: re.findall(r'"((?:[^"\\]|\\.)*)"', strings)[4:] for row, strings in ROW.findall(text)}


def test_commands(root, game):
    path = root / COMMANDS[game]
    if not path.is_file():
        return set()
    return set(COMMAND.findall(path.read_text(encoding="utf-8-sig").partition(" string RunCommand(")[2].partition("\n    }\n")[0]))


def offer_problems(kind, offered, checks):
    """Rows or commands ({game: {id: values}}) that no check names, or that one names wrongly."""
    problems = []
    named = {game: {} for game in GAMES}
    for where, check in checks:
        games = (check["only_in"],) if check.get("only_in") in GAMES else GAMES
        entries = [entry.partition("=")[::2] for entry in check.get(kind + "s") or []]
        for name, value in entries:
            holders = [game for game in GAMES if name in offered[game]]
            if not holders:
                problems.append(f"{where}: no game has the {kind} {name}")
            if "only_in" in check and holders and holders != list(games):
                problems.append(f"{where}: the other game has the {kind} {name} too")
            for game in set(holders) & set(games):
                if value and value not in offered[game][name]:
                    problems.append(f"{where}: {kind} {name} has no value {value} in {game}")
                named[game].setdefault(name, set()).add(value)
        for game in games:
            if entries and not any(name in offered[game] for name, _ in entries):
                problems.append(f"{where}: names no {kind} of {game}")
    for game in GAMES:
        for name, values in offered[game].items():
            covered = named[game].get(name)
            if covered is None:
                problems.append(f"{kind} {name} of {game} belongs to no check")
            elif "" not in covered and set(values) - covered:
                problems.append(f"{kind} {name} of {game}: no check for " + ", ".join(sorted(set(values) - covered)))
    first, second = GAMES
    for name in sorted(set(offered[first]) & set(offered[second])):
        if offered[first][name] != offered[second][name]:
            problems.append(f"{kind} {name} does not offer the same values in both games")
    return problems


# ── the record ───────────────────────────────────────────────────────────────

def _said(value):
    return isinstance(value, str) and len(value.strip()) >= MINIMUM_TEXT


class Repository:
    def __init__(self, root):
        self.root = root
        self.now = files_now(root)
        self._past = {}

    def at(self, commit):
        if commit not in self._past:
            self._past[commit] = files_at(self.root, commit)
        return self._past[commit]


def changed_since(repository, feature, commit):
    """The feature's files that differ between a build and now; None without that commit."""
    past = repository.at(commit)
    if past is None:
        return None
    before, now = chosen(past, feature["sources"]), chosen(repository.now, feature["sources"])
    return sorted(name for name in before.keys() | now.keys() if before.get(name) != now.get(name))


def evidence_problems(repository, versions, feature, check, game):
    entry = (check.get("verified") or {}).get(game)
    if not isinstance(entry, dict) or not _said(entry.get("seen")):
        return [f"is not verified in {game}"]
    problems = []
    if entry.get("game") != versions.get(game):
        problems.append(f"was seen in {game} {entry.get('game')}, not in {versions.get(game)}")
    commit = str(entry.get("commit"))
    changed = changed_since(repository, feature, commit) if re.fullmatch(r"[0-9a-f]{7,40}", commit) else None
    if changed is None:
        problems.append(f"names no commit of this repository for {game}")
    elif changed:
        holds = check.get("still_holds") or {}
        if holds.get("digest") != digest(chosen(repository.now, feature["sources"])) or not _said(holds.get("reason")):
            more = f" and {len(changed) - 3} more" if len(changed) > 3 else ""
            problems.append(f"changed since it was seen in {game}: " + ", ".join(changed[:3]) + more)
    return problems


def check_problems(repository, versions, feature, check):
    problems = []
    unknown = set(check) - CHECK_FIELDS
    if unknown:
        problems.append("unknown field " + ", ".join(sorted(unknown)))
    if not check.get("name"):
        problems.append("has no name")
    if "only_in" not in check:
        for game in GAMES:
            problems += evidence_problems(repository, versions, feature, check, game)
        problems += [f"names an unknown game: {game}" for game in set(check.get("verified") or {}) - set(GAMES)]
        return problems
    if check["only_in"] not in GAMES:
        return problems + ["only_in names no game"]
    if "verified" in check:
        problems.append("is both verified in the two games and only in one")
    for field in ("reason", "looked_at"):
        if not _said(check.get(field)):
            problems.append(f"does not say {field.replace('_', ' ')}")
    other = GAMES[1 - GAMES.index(check["only_in"])]
    if str(versions.get(other)) not in str(check.get("looked_at")):
        problems.append(f"looked_at does not name {other} {versions.get(other)}")
    return problems


def problems(root, record):
    repository = Repository(root)
    versions = record.get("games") or {}
    features = record.get("features") or []
    found, seen, covered, checks = [], set(), set(), []
    if not features:
        found.append("the record lists no features")
    for feature in features:
        name = feature.get("id") or "?"
        if name in seen or name == "?":
            found.append(f"{name}: missing or repeated id")
        seen.add(name)
        unknown = set(feature) - FEATURE_FIELDS
        if unknown:
            found.append(f"{name}: unknown field " + ", ".join(sorted(unknown)))
        for pattern in feature.get("sources") or []:
            if not matching(repository.now, [pattern]):
                found.append(f"{name}: names no source file with {pattern}")
        if not feature.get("sources"):
            found.append(f"{name}: names no source files")
            continue
        covered.update(matching(repository.now, feature["sources"]))
        if not feature.get("checks"):
            found.append(f"{name}: has no checks")
        for check in feature.get("checks") or []:
            where = f"{name}/{check.get('id') or '?'}"
            if where in seen or where.endswith("/?"):
                found.append(f"{where}: missing or repeated id")
            seen.add(where)
            checks.append((where, check))
            found += [f"{where}: {problem}" for problem in check_problems(repository, versions, feature, check)]
    found += [f"{name}: belongs to no feature" for name in repository.now if name not in covered]
    found += offer_problems("row", {game: mod_rows(root, game) for game in GAMES}, checks)
    found += offer_problems("command", {game: dict.fromkeys(test_commands(root, game), ()) for game in GAMES}, checks)
    return found


def load(root):
    return json.loads((root / RECORD).read_text(encoding="utf-8"))


def save(root, record):
    (root / RECORD).write_bytes((json.dumps(record, indent=1, ensure_ascii=False) + "\n").encode("utf-8"))


def find(record, name):
    for feature in record["features"]:
        for check in feature["checks"]:
            if f"{feature['id']}/{check['id']}" == name:
                return feature, check
    raise SystemExit(f"no such check: {name}")


def enter_seen(root, game, commit, lines):
    record = load(root)
    commit = git(root, "rev-parse", "--verify", commit + "^{commit}").strip()
    for line in filter(str.strip, lines):
        name, _, text = line.partition(":")
        _, check = find(record, name.strip())
        if "only_in" in check:
            raise SystemExit(f"{name}: is only in {check['only_in']}")
        if not _said(text):
            raise SystemExit(f"{name}: say what was seen")
        check.setdefault("verified", {})[game] = {"commit": commit, "game": record["games"][game], "seen": text.strip()}
    save(root, record)


def still_holds(root, reason, names):
    """Only for a check whose files changed after both games were seen, so nobody confirms by habit."""
    record, repository = load(root), Repository(root)
    if not _said(reason):
        raise SystemExit("say why the change cannot matter")
    for name in names:
        feature, check = find(record, name)
        left = [problem for problem in check_problems(repository, record["games"], feature, check)
                if not problem.startswith("changed since")]
        if left or "only_in" in check:
            raise SystemExit(f"{name}: " + ("; ".join(left) or "nothing was seen that could still hold"))
        if not any(changed_since(repository, feature, entry["commit"]) for entry in check["verified"].values()):
            raise SystemExit(f"{name}: nothing changed since it was seen")
        check["still_holds"] = {"digest": digest(chosen(repository.now, feature["sources"])), "reason": reason.strip()}
    save(root, record)


# ── startup methods ──────────────────────────────────────────────────────────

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
    seen = commands.add_parser("seen")
    seen.add_argument("game", choices=GAMES)
    seen.add_argument("commit")
    holds = commands.add_parser("still-holds")
    holds.add_argument("reason")
    holds.add_argument("ids", nargs="+")
    options = parser.parse_args(arguments)
    if options.command == "seen":
        enter_seen(ROOT, options.game, options.commit, sys.stdin.read().splitlines())
        return 0
    if options.command == "still-holds":
        still_holds(ROOT, options.reason, options.ids)
        return 0
    try:
        found = problems(ROOT, load(ROOT))
    except (OSError, ValueError, AttributeError, TypeError, KeyError, subprocess.CalledProcessError) as error:
        found = [f"{RECORD} cannot be checked: {error!r}"]
    for problem in found:
        print(problem, file=sys.stderr)
    print(f"parity: {len(found)} problem(s)" if found else "parity: every feature is settled in both games")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main())

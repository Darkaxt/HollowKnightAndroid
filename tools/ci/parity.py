#!/usr/bin/env python3
"""Hollow Knight and Silksong must have the same features before anything is published.

docs/parity/ lists every feature (one file per feature, plus index.json) with the files that make it, and under "checks" each
behaviour that can work or fail on its own. A check is settled in one of two ways:

  * "verified": for each of the two games what was seen, the commit of the build it was seen
                in, and the version of the game; or
  * "only_in":  the one game that has it, with the reason why the other has nothing like it,
                what was looked at in the current version of the other game, and the commit
                whose files that was held against ("reviewed").

There is no third way: a behaviour that is missing, planned or half done keeps the check red.
What was seen counts for the files as they were in that build. When one of the feature's
files, or a file whose classes they use, is different now, it has to be seen again, or someone who read the change says for
that check why it cannot matter ("still_holds", which ends with the next change). What was
seen in an earlier version of a game counts only when "still_holds" also names both versions:
the row's own code and the methods of the game it uses were compared and are the same. An
exception is reviewed again when a file of its feature changed. Both also end when the check
itself is changed: its name, rows, commands, the values its rows offer, or its reason.

Nothing can be left out: every tracked file that ends up in the app belongs to a feature, and
every row of the Mods menus and every action of the test commands to a check. A check of both
games names what both have, or as "charm=equip|crest=equip" what Hollow Knight has and what
answers to it in Silksong. A row that both games have offers the same values in both. The help text of the commands lists the actions,
and has to list exactly those that the code answers to.

  parity.py check                             exits 1 and lists what is not settled
  parity.py seen GAME COMMIT < lines          enters what was seen; a line is "feature/check: text"
            --game-version VERSION            when it was seen in an earlier version of the game
  parity.py still-holds REASON ID ...         the files changed, but not what these checks say
            --earlier-game                    and neither did what they use of the game since the version they were seen in
  parity.py reviewed COMMIT ID ...            the reasons of these exceptions hold for that commit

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
RECORD = pathlib.PurePosixPath("docs/parity")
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
CHECK_FIELDS = {"id", "name", "rows", "commands", "verified", "only_in", "reason", "looked_at", "reviewed", "still_holds"}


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


TYPE = re.compile(r"^ {0,4}(?:[a-z]+ )*(?:class|struct|interface|enum|object) ([A-Z]\w+)", re.MULTILINE)
NOT_CODE = re.compile(r'"(?:[^"\\\n]|\\.)*"|//[^\n]*')
TOOL = re.compile(r"tools/([\w-]+)/")


def used_files(root, names):
    """{file: the files with the classes it names, and the other parts of its own}, one step and no further."""
    code = {name: NOT_CODE.sub("", (root / name).read_text(encoding="utf-8-sig"))
            for name in names if name.endswith((".cs", ".kt", ".java"))}
    homes = {}
    for name, text in code.items():
        for type_name in TYPE.findall(text):
            homes.setdefault(type_name, set()).add(name)

    def reaches(name, other):
        mine, theirs = TOOL.match(name), TOOL.match(other)
        return name.rpartition(".")[2] == other.rpartition(".")[2] and (
            (mine and mine[1]) == (theirs and theirs[1]) or bool(theirs) and theirs[1] == "shared-patches")

    return {name: {home for word in set(re.findall(r"\b[A-Z]\w+", text)) & homes.keys()
                   for home in homes[word] if home != name and reaches(name, home)}
            for name, text in code.items()}


# ── what the games offer ─────────────────────────────────────────────────────

ROW = re.compile(r'\b(?:Row|Cheat)\(\s*"(\w+)",\s*(?:"\w+",\s*)?TweakControlKind\.\w+,((?:\s*"(?:[^"\\]|\\.)*"\s*,?)+)\)')
CASE = re.compile(r'^            case "([\w-]+)":', re.MULTILINE)
HELP = re.compile(r'const string CommandHelp =((?:\s*\+?\s*"(?:[^"\\]|\\.)*")+)')
WORD = re.compile(r'\b(?:a\[1\]|sub|verb)\s*[!=]=\s*"([\w-]+)"')
WORD_SWITCH = re.compile(r'switch \((?:a\[1\]|sub|verb)\)')
HANDLER = re.compile(r'\b(?:[\w.]*?(\w+)\.)?(\w+)\((?:a|line)\b')


def mod_rows(root, game):
    """{row: its values} of the game's Mods menu."""
    path = root / MOD_ROWS[game]
    if not path.is_file():
        return {}
    text = path.read_text(encoding="utf-8-sig")
    # After the group, the title, the description and the default.
    return {row: re.findall(r'"((?:[^"\\]|\\.)*)"', strings)[4:] for row, strings in ROW.findall(text)}


def _alternatives(text):
    """Splits at each | that is in no bracket."""
    parts, depth = [""], 0
    for character in text:
        depth += (character in "<[") - (character in ">]")
        if character == "|" and not depth:
            parts.append("")
        else:
            parts[-1] += character
    return [part.strip() for part in parts]


def help_entries(root, game):
    """{command: what the help text writes after it}."""
    path = root / COMMANDS[game]
    text = HELP.search(path.read_text(encoding="utf-8-sig")) if path.is_file() else None
    if not text:
        return {}
    listed = "".join(re.findall(r'"((?:[^"\\]|\\.)*)"', text[1])).replace("\\n", "")
    return {name: rest for name, _, rest in (entry.partition(" ") for entry in _alternatives(listed))}


def test_commands(root, game):
    """
    {command: its actions} by the help text. "" is the command by itself, when it does something then:
    "skin <list|row N>" has two actions, "inv [fsm|send <event>]" three, "hit <damage> [near]" only "".
    """
    found = {}
    for name, rest in help_entries(root, game).items():
        actions = [""]
        group = re.match(r"<(.*)>|\[(.*)\]", rest) if len(_alternatives(rest)) == 1 else None
        inner = (group[1] or group[2]) if group else ""
        # A single <argument> or [argument] is no action, but [why <scene>] is one.
        if "|" in inner or re.match(r"[\w-]+ ", inner):
            actions = ([] if group[1] else [""]) + [part.split()[0] for part in _alternatives(inner)]
        found[name] = actions
    return found


def _body(text, start):
    """The block that opens at or after a position."""
    begin = text.find("{", start)
    depth = 0
    for end in range(begin, len(text)):
        depth += (text[end] == "{") - (text[end] == "}")
        if not depth:
            return text[begin:end + 1]
    return text[begin:]


def handled_words(root, game):
    """{command: the action words its code compares with}, following it into the method that handles it."""
    main = root / COMMANDS[game]
    if not main.is_file():
        return {}
    own = {path.stem: path.read_text(encoding="utf-8-sig") for path in sorted(main.parent.glob(main.stem + "*.cs"))}
    sources = [path for folder in (f"tools/{game}-patches/src", "tools/shared-patches/src")
               for path in sorted((root / folder).rglob("*.cs"))]

    def method(owner, name):
        if not owner:
            texts = own.values()
        else:   # a class, or a field named after its class: companion of DsCompanion
            texts = [path.read_text(encoding="utf-8-sig") for path in sources if path.stem.lower().endswith(owner.lstrip("_").lower())]
        for text in texts:
            match = re.search(r"\b(?:string|bool) " + name + r"\(string(?:\[\])? \w+[^;{]*\)\s*\{", text)
            if match:
                return _body(text, match.start())
        return ""

    text = own[main.stem]
    start = re.search(r"\bstring RunCommand\(", text)
    if not start:
        return {}
    body = _body(text, start.start())
    found = {}
    labels = list(CASE.finditer(body))
    for label, following in zip(labels, labels[1:] + [None]):
        part = body[label.end():following.start() if following else len(body)]
        words = set(WORD.findall(part))
        for owner, name in HANDLER.findall(part):
            called = method(owner, name)
            words |= set(WORD.findall(called))
            for switch in WORD_SWITCH.finditer(called):
                block = _body(called, switch.start())
                indent = min((len(space) for space in re.findall(r'^( *)case "', block, re.MULTILINE)), default=0)
                words |= set(re.findall(r'^ {%d}case "([\w-]+)":' % indent, block, re.MULTILINE))
        found[label[1]] = words
    return found


def help_problems(root, game, listed):
    handled, entries = handled_words(root, game), help_entries(root, game)
    found = [f"command {name} of {game} is not in its help" for name in sorted(handled.keys() - listed.keys())]
    found += [f"command {name} of {game} is in its help, but does not exist" for name in sorted(listed.keys() - handled.keys())]
    for name in sorted(handled.keys() & listed.keys()):
        actions = set(listed[name]) - {""}
        for word in sorted(handled[name] ^ actions):
            # "pdset <field> <value>" covers the fields it treats in a way of their own. Actions have no capitals.
            if word in handled[name] and entries[name].startswith("<field> ") and re.search("[A-Z]", word):
                continue
            found.append(f"command {name} {word} of {game} is " + (
                "not in its help" if word in handled[name] else "in its help, but nothing compares with it"))
    return found


def answers(entry):
    """{game: (name, value)}: "geo=on" is the same in both games, "charm=give|crest=unlock" one of each."""
    parts = entry.split("|")
    if len(parts) > len(GAMES) or not all(parts):
        raise ValueError(f"not a name or a pair: {entry}")
    return {game: part.partition("=")[::2] for game, part in zip(GAMES, parts if len(parts) > 1 else parts * len(GAMES))}


def name_problems(kind, offered, checks):
    """
    What each game offers ({game: {name: values}}) and no check names, and what a check names wrongly.
    A check of both games needs every one of its names in both: one that only one game has stands
    beside its counterpart, so taking either away is found.
    """
    problems, named = [], {game: {} for game in GAMES}

    def missing(game, name, value):
        there = offered[game]
        if kind == "command":
            return None if value in there.get(name, ()) else f"{game} has no command {name} {value}".rstrip()
        if name not in there:
            return f"{game} has no row {name}"
        return f"row {name} has no value {value} in {game}" if value and value not in there[name] else None

    for where, check in checks:
        only = check.get("only_in")
        for entry in check.get(kind + "s") or []:
            said = answers(entry)
            for game in GAMES:
                name, value = said[game]
                wrong = missing(game, name, value)
                if only in GAMES and game != only:
                    if not wrong or kind == "row" and name in offered[game]:
                        problems.append(f"{where}: the other game has the {kind} {'='.join(filter(None, said[game]))} too")
                    continue
                if wrong:
                    problems.append(f"{where}: {wrong}")
                named[game].setdefault(name, set()).add(value)
    for game in GAMES:
        for name, values in sorted(offered[game].items()):
            covered = named[game].get(name)
            if kind == "command":
                problems += [f"command {name} {value}".rstrip() + f" of {game} belongs to no check"
                             for value in sorted(set(values) - (covered or set()))]
            elif covered is None:
                problems.append(f"row {name} of {game} belongs to no check")
            elif "" not in covered and set(values) - covered:
                problems.append(f"row {name} of {game}: no check for " + ", ".join(sorted(set(values) - covered)))
    return problems


def value_problems(rows):
    first, second = GAMES
    return [f"row {name} does not offer the same values in both games" for name in sorted(set(rows[first]) & set(rows[second]))
            if rows[first][name] != rows[second][name]]


# ── the record ───────────────────────────────────────────────────────────────

def _said(value):
    return isinstance(value, str) and len(value.strip()) >= MINIMUM_TEXT


class Repository:
    def __init__(self, root):
        self.root = root
        self.now = files_now(root)
        self.rows = {game: mod_rows(root, game) for game in GAMES}
        self.commands = {game: test_commands(root, game) for game in GAMES}
        self._past = {}
        self._used = used_files(root, self.now)

    def at(self, commit):
        if commit not in self._past:
            self._past[commit] = files_at(self.root, commit)
        return self._past[commit]


    def deciding(self, feature):
        """{name: content id} of the feature's files and of those they use."""
        own = matching(self.now, feature["sources"])
        names = set(own).union(*(self._used.get(name, ()) for name in own))
        return {name: self.now[name] for name in names}


def scope(repository, versions, feature, check):
    """What a check says, as one digest: who entered something for it entered it for exactly this."""
    rows = {entry: [repository.rows[game].get(row) for game, (row, _) in answers(entry).items()] for entry in check.get("rows") or []}
    said = [feature.get("name"), check.get("name"), rows, sorted(check.get("commands") or [])]
    if "only_in" in check:
        said += [check.get(field) for field in ("only_in", "reason", "looked_at")] + [versions]
    return hashlib.sha256(json.dumps(said, sort_keys=True).encode("utf-8")).hexdigest()[:16]


def changed_since(repository, feature, commit):
    """The files deciding over the feature that differ between a build and now; None without that commit."""
    past = repository.at(commit)
    if past is None:
        return None
    now = repository.deciding(feature)
    before = {**chosen(past, feature["sources"]), **{name: past[name] for name in now if name in past}}
    return sorted(name for name in before.keys() | now.keys() if before.get(name) != now.get(name))


def evidence_problems(repository, versions, feature, check, game):
    entry = (check.get("verified") or {}).get(game)
    if not isinstance(entry, dict) or not _said(entry.get("seen")):
        return [f"is not verified in {game}"]
    problems = []
    holds = check.get("still_holds") or {}
    held = holds.get("digest") == digest(repository.deciding(feature)) and _said(holds.get("reason"))
    # The versions are named, so a reason about our own files does not pass for one about the game.
    same_game = held and (holds.get("games") or {}).get(game) == [entry.get("game"), versions.get(game)]
    if entry.get("game") != versions.get(game) and not same_game:
        problems.append(f"was seen in {game} {entry.get('game')}, not in {versions.get(game)}")
    if entry.get("scope") != scope(repository, versions, feature, check):
        problems.append(f"says something else now than when it was seen in {game}")
    commit = str(entry.get("commit"))
    changed = changed_since(repository, feature, commit) if re.fullmatch(r"[0-9a-f]{7,40}", commit) else None
    if changed is None:
        problems.append(f"names no commit of this repository for {game}")
    elif changed and not held:
        more = f" and {len(changed) - 3} more" if len(changed) > 3 else ""
        problems.append(f"changed since it was seen in {game}: " + ", ".join(changed[:3]) + more)
    return problems


def review_problems(repository, versions, feature, check):
    entry = check.get("reviewed")
    if not isinstance(entry, dict):
        return ["is not reviewed: say with which commit its reason was compared"]
    if entry.get("scope") != scope(repository, versions, feature, check):
        return ["says something else now than when it was reviewed"]
    commit = str(entry.get("commit"))
    changed = changed_since(repository, feature, commit) if re.fullmatch(r"[0-9a-f]{7,40}", commit) else None
    if changed is None:
        return ["names no commit of this repository for its review"]
    more = f" and {len(changed) - 3} more" if len(changed) > 3 else ""
    return ["changed since it was reviewed: " + ", ".join(changed[:3]) + more] if changed else []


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
        if "reviewed" in check:
            problems.append("is reviewed, but only what is in one game can be")
        return problems
    if check["only_in"] not in GAMES:
        return problems + ["only_in names no game"]
    if "verified" in check:
        problems.append("is both verified in the two games and only in one")
    if "still_holds" in check:
        problems.append("is only in one game, so it is reviewed again instead")
    for field in ("reason", "looked_at"):
        if not _said(check.get(field)):
            problems.append(f"does not say {field.replace('_', ' ')}")
    other = GAMES[1 - GAMES.index(check["only_in"])]
    if str(versions.get(other)) not in str(check.get("looked_at")):
        problems.append(f"looked_at does not name {other} {versions.get(other)}")
    return problems + review_problems(repository, versions, feature, check)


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
    found += name_problems("row", repository.rows, checks) + value_problems(repository.rows)
    for game in GAMES:
        found += help_problems(root, game, repository.commands[game])
    found += name_problems("command", repository.commands, checks)
    return found


def load(root):
    folder = root / RECORD
    index_path = folder / "index.json"
    index = json.loads(index_path.read_text(encoding="utf-8"))
    if not isinstance(index, dict):
        raise ValueError(f"{RECORD}/index.json must be a JSON object")
    fmt = index.get("format", 1)
    if fmt != 1:
        raise ValueError(f"{RECORD}/index.json has unsupported format: {fmt!r}")
    order = index.get("features")
    if not isinstance(order, list) or not all(isinstance(fid, str) and fid for fid in order):
        raise ValueError(f"{RECORD}/index.json must list feature ids")
    seen_ids = set()
    for fid in order:
        if fid in seen_ids:
            raise ValueError(f"duplicate feature id in {RECORD}/index.json: {fid}")
        seen_ids.add(fid)
    present = {p.stem: p for p in sorted(folder.glob("*.json")) if p.name != "index.json"}
    extra = sorted(present.keys() - seen_ids)
    if extra:
        raise ValueError(f"feature file(s) missing from {RECORD}/index.json: {', '.join(extra)}")
    missing = [fid for fid in order if fid not in present]
    if missing:
        raise ValueError(f"index entry without a feature file in {RECORD}: {', '.join(missing)}")
    features = []
    for fid in order:
        feature = json.loads(present[fid].read_text(encoding="utf-8"))
        if not isinstance(feature, dict) or feature.get("id") != fid:
            actual = feature.get("id") if isinstance(feature, dict) else type(feature).__name__
            raise ValueError(f"{RECORD}/{fid}.json has id {actual!r}, expected {fid!r}")
        features.append(feature)
    return {"games": index["games"], "features": features}


def _write_if_changed(path, data):
    content = (json.dumps(data, indent=1, ensure_ascii=False) + "\n").encode("utf-8")
    if path.is_file() and path.read_bytes() == content:
        return
    path.write_bytes(content)


def save(root, record):
    folder = root / RECORD
    folder.mkdir(parents=True, exist_ok=True)
    features = record["features"]
    order = [feature["id"] for feature in features]
    _write_if_changed(folder / "index.json", {"format": 1, "games": record["games"], "features": order})
    keep = set(order)
    for feature in features:
        _write_if_changed(folder / f"{feature['id']}.json", feature)
    for existing in folder.glob("*.json"):
        if existing.name != "index.json" and existing.stem not in keep:
            existing.unlink()


def find(record, name):
    for feature in record["features"]:
        for check in feature["checks"]:
            if f"{feature['id']}/{check['id']}" == name:
                return feature, check
    raise SystemExit(f"no such check: {name}")


def _version(text):
    if not re.fullmatch(r"\d+(\.\d+)+", text):
        raise SystemExit(f"not a version: {text}")
    return tuple(map(int, text.split(".")))


def enter_seen(root, game, commit, lines, version=None):
    record, repository = load(root), Repository(root)
    current = record["games"][game]
    version = version or current
    if _version(version) > _version(current):
        raise SystemExit(f"{version} is later than {current}, the version of {game} in the record")
    commit = git(root, "rev-parse", "--verify", commit + "^{commit}").strip()
    for line in filter(str.strip, lines):
        name, _, text = line.partition(":")
        feature, check = find(record, name.strip())
        if "only_in" in check:
            raise SystemExit(f"{name}: is only in {check['only_in']}")
        if not _said(text):
            raise SystemExit(f"{name}: say what was seen")
        if version != current and (check.get("verified") or {}).get(game, {}).get("game") == current:
            raise SystemExit(f"{name}: was already seen in {current}")
        check.setdefault("verified", {})[game] = {
            "commit": commit, "game": version, "seen": text.strip(),
            "scope": scope(repository, record["games"], feature, check)}
    save(root, record)


def enter_reviewed(root, commit, names):
    record, repository = load(root), Repository(root)
    commit = git(root, "rev-parse", "--verify", commit + "^{commit}").strip()
    for name in names:
        feature, check = find(record, name)
        if "only_in" not in check:
            raise SystemExit(f"{name}: both games have it, so it has to be seen in both")
        check["reviewed"] = {"commit": commit, "scope": scope(repository, record["games"], feature, check)}
        left = check_problems(repository, record["games"], feature, check)
        if left:
            raise SystemExit(f"{name}: " + "; ".join(left))
    save(root, record)


def still_holds(root, reason, names, earlier_game=False):
    """
    Only for a check whose files changed after both games were seen, so nobody confirms by habit.
    earlier_game: the reason also says that what the check uses of the game is the same as in the version it was seen in.
    """
    record, repository = load(root), Repository(root)
    if not _said(reason):
        raise SystemExit("say why the change cannot matter")
    for name in names:
        feature, check = find(record, name)
        left = [problem for problem in check_problems(repository, record["games"], feature, check)
                if not problem.startswith("changed since") and not (earlier_game and problem.startswith("was seen in"))]
        if left or "only_in" in check:
            raise SystemExit(f"{name}: " + ("; ".join(left) or "nothing was seen that could still hold"))
        older = {game: [entry["game"], record["games"][game]] for game, entry in check["verified"].items()
                 if entry["game"] != record["games"][game]}
        if earlier_game and not older:
            raise SystemExit(f"{name}: was not seen in an earlier version of a game")
        if not older and not any(changed_since(repository, feature, entry["commit"]) for entry in check["verified"].values()):
            raise SystemExit(f"{name}: nothing changed since it was seen")
        check["still_holds"] = {"digest": digest(repository.deciding(feature)), "reason": reason.strip(),
                                **({"games": older} if older else {})}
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
    seen.add_argument("--game-version")
    holds = commands.add_parser("still-holds")
    holds.add_argument("reason")
    holds.add_argument("--earlier-game", action="store_true")
    holds.add_argument("ids", nargs="+")
    reviewed = commands.add_parser("reviewed")
    reviewed.add_argument("commit")
    reviewed.add_argument("ids", nargs="+")
    options = parser.parse_args(arguments)
    if options.command == "seen":
        enter_seen(ROOT, options.game, options.commit, sys.stdin.read().splitlines(), options.game_version)
        return 0
    if options.command == "still-holds":
        still_holds(ROOT, options.reason, options.ids, options.earlier_game)
        return 0
    if options.command == "reviewed":
        enter_reviewed(ROOT, options.commit, options.ids)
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

import copy
import importlib.util
import io
import json
import os
import pathlib
import re
import subprocess
import tempfile
import unittest
from unittest import mock


ROOT = pathlib.Path(__file__).resolve().parents[3]
WORKFLOW = ROOT / ".github" / "workflows" / "release.yml"

_spec = importlib.util.spec_from_file_location("parity", ROOT / "tools" / "ci" / "parity.py")
parity = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(parity)

HK, SS = parity.GAMES
VERSIONS = {HK: "1.5.12620", SS: "1.1.33502"}
RUMBLE = "tools/{}-patches/src/Rumble.cs"
CREST = "tools/silksong-patches/src/Crest.cs"


def adapter(*rows):
    lines = ['            Cheat("%s", TweakControlKind.Choice, "GROUP", "TITLE", "A \\"text\\".", "%s"%s),'
             % (row, values[0], "".join(f', "{value}"' for value in values)) for row, values in rows]
    return "class Adapter {\n" + "\n".join(lines) + "\n}\n"


def commands(*entries, words=None):
    """A game's command file: entries as in its help, and for a command its code when it has actions."""
    words = words or {}
    cases = "".join(f'            case "{name}": {words.get(name, "return null;")}\n'
                    for name in (entry.split()[0] for entry in entries))
    # The case after the method is one of a command's own words, not a command.
    return ('class Commands\n{\n    const string CommandHelp =\n        "' + ' | " +\n        "'.join(entries) + '\\n";\n\n'
            "    string RunCommand(string line)\n    {\n        switch (line)\n        {\n" + cases +
            '        }\n    }\n\n    static string Bag(string[] a, object game)\n    {\n        switch (a[1])\n        {\n'
            '            case "list": return "";\n            case "give":\n                switch (a[2]) {\n'
            '                    case "nested": return "";\n                }\n                return "";\n        }\n    }\n}\n')


BAG = {"bag": "return Bag(a, game);"}


class TemporaryRepository(unittest.TestCase):
    """Two small games in a real Git repository, with a record in which everything is settled."""

    def setUp(self):
        directory = tempfile.TemporaryDirectory(ignore_cleanup_errors=True)
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        self.git("init", "-q")
        for game in parity.GAMES:
            self.put(RUMBLE.format(game), "class A { }\n")
            self.put(parity.MOD_ROWS[game], adapter(("damage", ("vanilla", "none")), ("speed", ("off", "on"))))
            self.put(parity.COMMANDS[game], commands("report"))
        self.put(CREST, "class Crest { }\n")
        self.put("docs/readme.md", "text\n")
        self.built = self.commit()
        self.record = {"games": dict(VERSIONS), "features": [
            {"id": "rumble", "name": "Rumble", "sources": ["tools/*/src/Rumble.cs"],
             "checks": [self.verified("hits"), self.verified("off")]},
            {"id": "crest", "name": "Crests", "sources": [CREST], "checks": [
                {"id": "locks", "name": "Locked crests", "only_in": SS, "reason": "Hollow Knight has no crests, only charms.",
                 "looked_at": "PlayerData of Hollow Knight 1.5.12620", "reviewed": {"commit": self.built}}]},
            {"id": "mods", "name": "Mods", "sources": ["tools/*/src/mods/*", "tools/*Commands.cs"], "checks": [
                self.verified("no-damage", rows=["damage=none"]), self.verified("damage", rows=["damage=vanilla"]),
                self.verified("speed", rows=["speed"]), self.verified("report", commands=["report"])]},
        ]}
        self.scoped()

    def git(self, *arguments):
        return subprocess.run(["git", "-C", str(self.root), "-c", "user.name=t", "-c", "user.email=t@example.invalid",
                               "-c", "core.autocrlf=false", "-c", "commit.gpgsign=false", *arguments],
                              check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True).stdout.strip()

    def put(self, name, text):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(text.encode("utf-8"))

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-q", "--allow-empty", "-m", "x")
        return self.git("rev-parse", "HEAD")

    def verified(self, name, **more):
        return {"id": name, "name": name, **more, "verified": {
            game: {"commit": self.built, "game": VERSIONS[game], "seen": "It was watched on the device."} for game in parity.GAMES}}

    def scoped(self):
        """Enters what each check says now, as `seen` and `reviewed` do."""
        repository = parity.Repository(self.root)
        for feature in self.record["features"]:
            for check in feature["checks"]:
                for entry in [check["reviewed"]] if "only_in" in check else check["verified"].values():
                    entry["scope"] = parity.scope(repository, self.record["games"], feature, check)

    def check(self, feature, index=0):
        return self.record["features"][feature]["checks"][index]

    def found(self, record=None):
        return parity.problems(self.root, record or self.record)

    def assert_blocked(self, expected, record=None):
        found = self.found(record)
        self.assertTrue(any(expected in problem for problem in found), found)

    def run_gate(self, write=True):
        if write:
            parity.save(self.root, self.record)
        with mock.patch.object(parity, "ROOT", self.root), mock.patch("sys.stdout", io.StringIO()), \
                mock.patch("sys.stderr", io.StringIO()):
            return parity.main(["check"])


class ParityCheckTest(TemporaryRepository):
    def test_a_settled_record_passes_and_one_open_check_stops_the_release(self):
        self.assertEqual([], self.found())
        self.assertEqual(0, self.run_gate())
        del self.check(0, 1)["verified"][HK]
        self.assertEqual(["rumble/off: is not verified in hollow-knight"], self.found())
        self.assertEqual(1, self.run_gate())

    def test_a_record_that_cannot_be_read_stops_the_release(self):
        self.record["features"][0]["checks"][0]["verified"] = "yes"
        self.assertEqual(1, self.run_gate())
        (self.root / parity.RECORD / "index.json").write_text("[]\n", encoding="utf-8")
        self.assertEqual(1, self.run_gate(write=False))

    def test_a_later_commit_that_leaves_the_files_alone_keeps_the_evidence(self):
        self.put("README.md", "text\n")
        self.commit()
        self.assertEqual([], self.found())

    def test_a_change_in_one_game_makes_the_feature_stale_in_both(self):
        self.put(RUMBLE.format(HK), "class B { }\n")
        for game in parity.GAMES:
            self.assert_blocked(f"rumble/hits: changed since it was seen in {game}: " + RUMBLE.format(HK))
        self.commit()
        self.assert_blocked("rumble/hits: changed since")
        self.assertFalse([problem for problem in self.found() if problem.startswith("mods/")])

    def test_a_removed_and_an_added_file_make_it_stale(self):
        (self.root / RUMBLE.format(HK)).unlink()
        self.assert_blocked("rumble/hits: changed since")
        self.put(RUMBLE.format(HK), "class A { }\n")
        self.assertEqual([], self.found())
        self.put("tools/shared-patches/src/Rumble.cs", "class S { }\n")
        self.git("add", "-A")
        self.assert_blocked("rumble/hits: changed since")

    def test_evidence_of_an_older_build_or_game_does_not_count(self):
        self.put(RUMBLE.format(SS), "class B { }\n")
        now = self.commit()
        for check in self.record["features"][0]["checks"]:
            check["verified"][HK]["commit"] = check["verified"][SS]["commit"] = now
        self.assertEqual([], self.found())
        self.check(0)["verified"][SS]["commit"] = self.built
        self.assertEqual(1, len(self.found()))
        self.check(0)["verified"][SS]["commit"] = now
        self.record["games"][SS] = "1.2.0"
        self.assert_blocked("rumble/hits: was seen in silksong 1.1.33502, not in 1.2.0")

    def test_what_only_one_game_has_is_looked_at_again_in_a_new_version_of_the_other(self):
        self.record["games"][HK] = "1.5.99999"
        self.assert_blocked("crest/locks: looked_at does not name hollow-knight 1.5.99999")
        self.assert_blocked("crest/locks: says something else now than when it was reviewed")

    def test_an_exception_is_reviewed_again_when_its_feature_or_its_reason_changes(self):
        self.put(CREST, "class Crest { int locks; }\n")
        now = self.commit()
        self.assertEqual(["crest/locks: changed since it was reviewed: " + CREST], self.found())
        self.check(1)["reviewed"]["commit"] = now
        self.assertEqual([], self.found())
        self.check(1)["reason"] = "Hollow Knight has charms, which are never locked."
        self.assertEqual(["crest/locks: says something else now than when it was reviewed"], self.found())

    def test_a_file_that_the_features_files_use_makes_it_stale_too(self):
        helper, others = "tools/shared-patches/src/Motor.cs", "tools/silksong-patches/src/Motor.cs"
        self.put(helper, "namespace N\n{\n    public static class Motor { }\n}\n")
        self.put(others, "class Other { }\n")
        self.put(RUMBLE.format(HK), "class A { void On() { Motor.Run(); } } // Other\n")
        self.record["features"][1]["sources"] += [helper, others]
        now = self.commit()
        for check in self.record["features"][0]["checks"]:
            for game in parity.GAMES:
                check["verified"][game]["commit"] = now
        self.record["features"][1]["checks"][0]["reviewed"]["commit"] = now
        self.assertEqual([], self.found())
        self.put(others, "class Other { int x; }\n")
        self.assertFalse([problem for problem in self.found() if "rumble" in problem])
        self.put(helper, "namespace N\n{\n    public static class Motor { int x; }\n}\n")
        self.assert_blocked(f"rumble/hits: changed since it was seen in {HK}: {helper}")

    def test_what_was_seen_counts_for_what_the_check_said_then(self):
        for change in ({"name": "hits and misses"}, {"commands": ["report"]}, {"rows": ["speed"]}):
            record = copy.deepcopy(self.record)
            record["features"][0]["checks"][0].update(change)
            for game in parity.GAMES:
                self.assert_blocked(f"rumble/hits: says something else now than when it was seen in {game}", record)
        # Another value for a row, though the file with the rows were to say that it still holds.
        for game in parity.GAMES:
            self.put(parity.MOD_ROWS[game], adapter(("damage", ("vanilla", "none")), ("speed", ("off", "on", "faster"))))
        self.commit()
        parity.save(self.root, self.record)
        with self.assertRaises(SystemExit):
            parity.still_holds(self.root, "Only another value was added.", ["mods/speed"])
        self.assert_blocked("mods/speed: says something else now")

    def test_every_shipped_file_must_belong_to_a_feature(self):
        for name in ("tools/silksong-patches/src/New.cs", "tools/a-new-tool/run.sh",
                     "src/SilksongLauncher.Launcher/app/src/main/res/layout/new.xml", "Directory.Build.props"):
            self.put(name, "new\n")
            self.git("add", "-A")
            self.assert_blocked(f"{name}: belongs to no feature")
        for name in ("docs/x.md", "tools/shared-patches-tests/New.cs"):
            self.put(name, "new\n")
            self.git("add", "-A")
            self.assertFalse([problem for problem in self.found() if name in problem])

    def test_each_way_to_leave_a_check_unsettled_blocks(self):
        entry = self.check(0)["verified"][SS]

        def changed(feature, **fields):
            record = copy.deepcopy(self.record)
            check = record["features"][feature]["checks"][0]
            check.update(fields)
            for name in [name for name, value in check.items() if value is None]:
                del check[name]
            return record

        for expected, record in (
            ("not verified in hollow-knight", changed(0, verified={SS: entry})),
            ("not verified in silksong", changed(0, verified={HK: entry, SS: {**entry, "seen": "yes"}})),
            ("not verified in hollow-knight", changed(0, verified=None)),
            ("names no commit", changed(0, verified={HK: entry, SS: {**entry, "commit": "0" * 40}})),
            ("names no commit", changed(0, verified={HK: entry, SS: {**entry, "commit": "HEAD"}})),
            ("unknown game", changed(0, verified={HK: entry, SS: entry, "other": entry})),
            ("does not say reason", changed(1, reason="")),
            ("does not say looked at", changed(1, looked_at=None)),
            ("only_in names no game", changed(1, only_in="neither")),
            ("both verified", changed(1, verified={HK: entry, SS: entry})),
            ("is not reviewed", changed(1, reviewed=None)),
            ("names no commit", changed(1, reviewed={**self.check(1)["reviewed"], "commit": "0" * 40})),
            ("only what is in one game", changed(0, reviewed=self.check(1)["reviewed"])),
            ("reviewed again instead", changed(1, still_holds={"digest": "", "reason": "It cannot matter at all."})),
            ("unknown field deferred", changed(0, deferred="to the next release")),
            ("missing or repeated id", changed(0, id="off")),
            ("lists no features", {"games": VERSIONS, "features": []}),
        ):
            with self.subTest(expected=expected):
                self.assert_blocked(expected, record)

    def test_a_feature_needs_sources_and_checks(self):
        self.record["features"][0]["checks"] = []
        self.assert_blocked("rumble: has no checks")
        self.record["features"][0]["sources"] = []
        self.assert_blocked("rumble: names no source files")
        self.record["features"][0]["sources"] = ["tools/gone.cs"]
        self.assert_blocked("rumble: names no source file with tools/gone.cs")


class RowsAndCommandsTest(TemporaryRepository):
    def rows(self, game, *rows):
        self.put(parity.MOD_ROWS[game], adapter(*rows))

    def test_a_row_of_one_game_needs_a_check_with_its_counterpart_or_a_reason(self):
        self.rows(SS, ("damage", ("vanilla", "none")), ("speed", ("off", "on")), ("flash", ("off", "on")))
        self.assert_blocked("row flash of silksong belongs to no check")
        self.record["features"][2]["checks"].append(self.verified("flash", rows=["flash"]))
        self.assert_blocked("mods/flash: hollow-knight has no row flash")
        self.check(2, 4)["rows"] = ["speed|flash"]
        self.scoped()
        self.assertFalse([problem for problem in self.found_now() if "flash" in problem])
        self.rows(SS, ("damage", ("vanilla", "none")), ("speed", ("off", "on")))
        self.assert_blocked("mods/flash: silksong has no row flash")

    def test_the_same_row_offers_the_same_values_in_both_games(self):
        self.rows(HK, ("damage", ("vanilla", "none", "prevent_death")), ("speed", ("off", "on")))
        self.assert_blocked("row damage does not offer the same values in both games")
        self.assert_blocked("row damage of hollow-knight: no check for prevent_death")

    def test_a_check_cannot_name_what_does_not_exist(self):
        self.check(2, 2)["rows"] = ["speed", "gone"]
        self.assert_blocked("mods/speed: hollow-knight has no row gone")
        self.check(2, 0)["rows"] = ["damage=some"]
        self.assert_blocked("mods/no-damage: row damage has no value some")

    def test_a_row_that_both_games_have_is_not_in_one_only(self):
        self.check(1)["rows"] = ["speed"]
        self.assert_blocked("crest/locks: the other game has the row speed too")

    def test_a_command_of_one_game_needs_an_answer_too(self):
        self.put(parity.COMMANDS[HK], commands("report", "companion"))
        self.assertEqual({"report": [""], "companion": [""]}, parity.test_commands(self.root, HK))
        self.assertEqual(["command companion of hollow-knight belongs to no check"], self.found_now())

    def found_now(self):
        """Without what follows from the files having changed."""
        return [problem for problem in self.found() if "changed since" not in problem]

    def test_the_actions_of_a_command_are_in_its_help(self):
        self.put(parity.COMMANDS[HK], commands(
            "report", "sprites [text]", "hit <damage> [hp] [near]", "collect [why <scene>]", "skin <list|row N>",
            "fsm <find <text>|set <object>>", "inv [fsm|send <event>]", "tab <id>"))
        self.assertEqual({"report": [""], "sprites": [""], "hit": [""], "collect": ["", "why"], "skin": ["list", "row"],
                          "fsm": ["find", "set"], "inv": ["", "fsm", "send"], "tab": [""]}, parity.test_commands(self.root, HK))

    def test_an_action_that_one_game_lacks_does_not_hide_behind_the_command(self):
        self.put(parity.COMMANDS[HK], commands(
            "report", "bag [list|sort]", words={"bag": 'if (a[1] == "list" || a[1] == "sort") return "";'}))
        self.put(parity.COMMANDS[SS], commands("report", "bag <list|sort|give <name>>", words={
            "bag": 'if (a[1] == "sort") return ""; return Bag(a, game);'}))
        self.record["features"][2]["checks"].append(self.verified("bag", commands=["bag"]))
        self.scoped()
        self.assertEqual({"mods/bag: silksong has no command bag"} | {
            f"command bag {action} of {game} belongs to no check" for action, game in (
                ("list", HK), ("list", SS), ("sort", HK), ("sort", SS), ("give", SS))},
                         set(self.found_now()))
        self.check(2, 4)["commands"] = ["bag|bag=list", "bag=list", "bag=sort"]
        self.scoped()
        self.assertEqual(["command bag give of silksong belongs to no check"], self.found_now())
        self.record["features"][2]["checks"].append(self.verified("give", commands=["bag=give"]))
        self.scoped()
        self.assertEqual(["mods/give: hollow-knight has no command bag give"], self.found_now())
        exception = {**copy.deepcopy(self.check(1)), "id": "give", "commands": ["bag=give", "bag=list"]}
        self.record["features"][2]["checks"][5] = exception
        self.scoped()
        self.assertEqual(["mods/give: the other game has the command bag=list too"], self.found_now())

    def test_taking_any_shared_action_away_from_one_game_is_found(self):
        shared = parity.load(ROOT)
        checks = [(f"{f['id']}/{c['id']}", c) for f in shared["features"] for c in f["checks"]]
        for kind, read in (("command", parity.test_commands), ("row", parity.mod_rows)):
            offered = {game: read(ROOT, game) for game in parity.GAMES}
            self.assertEqual([], parity.name_problems(kind, offered, checks))
            for game in parity.GAMES:
                for name in offered[game]:
                    for value in offered[game][name] if kind == "command" else [None]:
                        less = copy.deepcopy(offered)
                        if value is None or len(less[game][name]) == 1:
                            del less[game][name]
                        else:
                            less[game][name].remove(value)
                        with self.subTest(game=game, name=name, value=value):
                            self.assertTrue([p for p in parity.name_problems(kind, less, checks) if f"{game} has no {kind} {name}" in p])

    def test_the_help_lists_what_the_code_answers_to(self):
        self.put(parity.COMMANDS[HK], commands("report", "bag <list>", words=BAG))
        self.assert_blocked("command bag give of hollow-knight is not in its help")
        self.put(parity.COMMANDS[HK], commands("report", "bag <list|give|take>", words=BAG))
        self.assert_blocked("command bag take of hollow-knight is in its help, but nothing compares with it")
        self.assertFalse([problem for problem in self.found() if "nested" in problem])
        text = commands("report", "bag <list|give>", words=BAG)
        self.put(parity.COMMANDS[HK], text.replace('            case "bag"', '            case "hidden": return "";\n            case "bag"'))
        self.assert_blocked("command hidden of hollow-knight is not in its help")
        self.put(parity.COMMANDS[HK], text.replace("report | ", "report | gone | ").replace('"report"', '"report"', 1))
        self.put(parity.COMMANDS[HK], text.replace('"report | " +', '"report | gone | " +'))
        self.assert_blocked("command gone of hollow-knight is in its help, but does not exist")

    def test_a_field_with_a_way_of_its_own_is_covered_by_the_placeholder_in_the_help(self):
        words = {"pdset": 'if (a[1] == "healthBlue") return "";'}
        self.put(parity.COMMANDS[HK], commands("report", "pdset <field> <value>", words=words))
        self.assertFalse([problem for problem in self.found() if "pdset healthBlue" in problem])
        for entry, code, word in (("pdset <field> <value>", 'if (a[1] == "list") return "";', "list"),
                                  ("pdset <list|sort>", words["pdset"], "healthBlue"),
                                  ("pdset <value>", words["pdset"], "healthBlue")):
            with self.subTest(entry=entry, word=word):
                self.put(parity.COMMANDS[HK], commands("report", entry, words={"pdset": code}))
                self.assert_blocked(f"command pdset {word} of hollow-knight is not in its help")

    def test_a_handler_in_another_file_is_read_too(self):
        self.put("tools/shared-patches/src/DsBag.cs",
                 "class DsBag\n{\n    public string Command(string[] words)\n    {\n        string sub = words[1];\n"
                 '        if (sub == "open") return "";\n        return "";\n    }\n}\n')
        self.git("add", "-A")
        self.put(parity.COMMANDS[HK], commands("report", "bag <list>", words={"bag": "return _bag.Command(a);"}))
        self.assert_blocked("command bag open of hollow-knight is not in its help")


class EnteringTest(TemporaryRepository):
    def setUp(self):
        super().setUp()
        parity.save(self.root, self.record)

    def test_seen_enters_the_full_commit_and_the_version_of_the_game(self):
        self.put(RUMBLE.format(HK), "class B { }\n")
        now = self.commit()
        text = "Watched again after the change."
        for game in parity.GAMES:
            parity.enter_seen(self.root, game, now[:10], [f"rumble/hits: {text}", "", f"rumble/off: {text}"])
        self.record = parity.load(self.root)
        entry = dict(self.check(0)["verified"][HK])
        self.assertEqual(16, len(entry.pop("scope")))
        self.assertEqual({"commit": now, "game": "1.5.12620", "seen": text}, entry)
        self.assertEqual([], self.found())

    def test_seen_refuses_what_it_cannot_enter(self):
        for line in ("rumble/gone: It was watched on the device.", "rumble/hits: yes", "crest/locks: It was watched there."):
            with self.subTest(line=line), self.assertRaises(SystemExit):
                parity.enter_seen(self.root, HK, self.built, [line])

    def test_reviewed_is_for_exceptions_and_for_the_files_as_they_are(self):
        self.put(CREST, "class Crest { int locks; }\n")
        now = self.commit()
        for commit, name in ((self.built, "crest/locks"), (now, "rumble/hits")):
            with self.subTest(name=name), self.assertRaises(SystemExit):
                parity.enter_reviewed(self.root, commit, [name])
        parity.enter_reviewed(self.root, now[:10], ["crest/locks"])
        self.record = parity.load(self.root)
        self.assertEqual(now, self.check(1)["reviewed"]["commit"])
        self.assertEqual([], self.found())

    def test_a_change_that_cannot_matter_is_said_for_each_check_and_ends_with_the_next(self):
        reason = "Only a comment in the file changed."
        with self.assertRaises(SystemExit):
            parity.still_holds(self.root, reason, ["rumble/hits"])
        self.put(RUMBLE.format(HK), "class A { } // text\n")
        self.commit()
        with self.assertRaises(SystemExit):
            parity.still_holds(self.root, "no", ["rumble/hits"])
        parity.still_holds(self.root, reason, ["rumble/hits"])
        self.record = parity.load(self.root)
        self.assertEqual({"rumble/off"}, {problem.split(":")[0] for problem in self.found()})
        self.put(RUMBLE.format(HK), "class B { }\n")
        self.assert_blocked("rumble/hits: changed since")

    def seen_in_an_earlier_game(self):
        del self.check(0)["verified"][SS]
        parity.save(self.root, self.record)
        parity.enter_seen(self.root, SS, self.built, ["rumble/hits: It was watched on the device."], "1.0.29980")
        self.record = parity.load(self.root)

    def test_an_earlier_game_counts_only_with_a_reason_that_names_it(self):
        old, reason = "rumble/hits: was seen in silksong 1.0.29980, not in 1.1.33502", "The row and the methods it uses are the same."
        self.seen_in_an_earlier_game()
        self.assertEqual([old], self.found())
        with self.assertRaises(SystemExit):   # a reason about our own files only
            parity.still_holds(self.root, reason, ["rumble/hits"])
        with self.assertRaises(SystemExit):
            parity.still_holds(self.root, "same", ["rumble/hits"], earlier_game=True)
        parity.still_holds(self.root, reason, ["rumble/hits"], earlier_game=True)
        self.record = parity.load(self.root)
        self.assertEqual({SS: ["1.0.29980", "1.1.33502"]}, self.check(0)["still_holds"]["games"])
        self.assertEqual([], self.found())
        without = copy.deepcopy(self.record)
        del without["features"][0]["checks"][0]["still_holds"]["games"]
        self.assertEqual([old], self.found(without))
        later = copy.deepcopy(self.record)
        later["games"][SS] = "1.2.0"
        self.assert_blocked("rumble/hits: was seen in silksong 1.0.29980, not in 1.2.0", later)
        self.put(RUMBLE.format(HK), "class B { }\n")
        self.assert_blocked(old)
        self.assert_blocked("rumble/hits: changed since it was seen in silksong")

    def test_an_earlier_game_is_refused_where_it_says_nothing(self):
        reason = "The row and the methods it uses are the same."
        with self.assertRaises(SystemExit):   # both games were seen as they are now
            parity.still_holds(self.root, reason, ["rumble/hits"], earlier_game=True)
        for version in ("1.0.29980", "1.2.0", "old"):   # newer evidence is there; later than the record; no version
            with self.subTest(version=version), self.assertRaises(SystemExit):
                parity.enter_seen(self.root, SS, self.built, ["rumble/hits: It was watched on the device."], version)

    def test_what_was_never_seen_cannot_still_hold(self):
        del self.check(0)["verified"][SS]
        parity.save(self.root, self.record)
        self.put(RUMBLE.format(HK), "class B { }\n")
        with self.assertRaises(SystemExit):
            parity.still_holds(self.root, "Only a comment in the file changed.", ["rumble/hits"])

    def test_split_record_errors_and_selective_writes(self):
        folder = self.root / parity.RECORD
        crest_path = folder / "crest.json"
        index_path = folder / "index.json"
        old_time = (1_700_000_000, 1_700_000_000)
        os.utime(crest_path, old_time)
        os.utime(index_path, old_time)
        self.put(RUMBLE.format(HK), "class B { }\n")
        now = self.commit()
        parity.enter_seen(self.root, HK, now, ["rumble/hits: Watched again after the change."])
        self.assertEqual(old_time[0], int(crest_path.stat().st_mtime))
        self.assertEqual(old_time[0], int(index_path.stat().st_mtime))

        # Feature file missing from index.json
        (folder / "orphan.json").write_text('{"id": "orphan"}\n', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "missing from .*index\\.json.*orphan"):
            parity.load(self.root)
        (folder / "orphan.json").unlink()

        # Index entry without a feature file
        crest_bytes = crest_path.read_bytes()
        crest_path.unlink()
        with self.assertRaisesRegex(ValueError, "without a feature file.*crest"):
            parity.load(self.root)
        crest_path.write_bytes(crest_bytes)

        # Feature file whose id differs from its filename
        wrong = json.loads(crest_bytes.decode("utf-8"))
        wrong["id"] = "other"
        crest_path.write_text(json.dumps(wrong), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "crest\\.json has id 'other', expected 'crest'"):
            parity.load(self.root)


class ParityOfThisRepositoryTest(unittest.TestCase):
    def test_only_evidence_can_be_missing_from_the_record(self):
        record = parity.load(ROOT)
        # CI checks out a copy without the history, so the commits of the evidence are not looked at here.
        evidence = ("is not verified in", "changed since it was", "names no commit of this repository", "was seen in",
                    "is not reviewed", "says something else now")
        self.assertEqual([], [problem for problem in parity.problems(ROOT, record)
                              if not any(text in problem for text in evidence)])

    def test_the_rows_and_commands_are_found(self):
        for game in parity.GAMES:
            with self.subTest(game=game):
                rows = parity.mod_rows(ROOT, game)
                text = (ROOT / parity.MOD_ROWS[game]).read_text(encoding="utf-8")
                self.assertEqual(len(re.findall(r"TweakControlKind\.\w+, *\"", text)), len(rows))
                self.assertEqual(["vanilla", "no_mask_loss", "prevent_death", "invincible"], rows["damage_received"])
                names = parity.test_commands(ROOT, game)
                self.assertLessEqual({"report", "companion", "mod", "newgame", "travel"}, names.keys())
                self.assertTrue(names.keys().isdisjoint({"give", "break"}))
                self.assertEqual({"list", "give", "hit", "break", "state"}, set(names["delivery"]))
                self.assertEqual([], parity.help_problems(ROOT, game, names))

    def test_a_change_in_what_decides_over_a_feature_makes_it_stale(self):
        launcher = "src/SilksongLauncher.Launcher/app/src/main/kotlin/dev/silksong/launcher/LauncherActivity.kt"
        sources = {feature["id"]: feature["sources"] for feature in parity.load(ROOT)["features"]}
        for feature, names in (("cloud-saves", [launcher]), ("save-marks", list(parity.COMMANDS.values())),
                               ("skip-intro", ["tools/shared-patches/src/Port/PortSettings.cs"]),
                               ("mods-loadout", ["tools/hollow-knight-patches/src/mods/HollowKnightInnateCharms.cs"])):
            with self.subTest(feature=feature):
                self.assertEqual(names, parity.matching(names, sources[feature]))

    def test_what_a_command_calls_makes_its_check_stale(self):
        """
        Checked with the real files. The last ones hand something over that the command only gets back, such as
        the folder of the saves, so no reference leads to them: the record names them.
        """
        repository, record = parity.Repository(ROOT), parity.load(ROOT)
        screens = "tools/silksong-patches/src/dualscreen/"
        for name, file in (("save-marks/new-game", "tools/shared-patches/src/Saves/SaveMarks.cs"),
                           ("test-commands/loadout-equip", "tools/hollow-knight-patches/src/mods/HollowKnightInnateCharms.cs"),
                           ("test-commands/inventory-page", "tools/hollow-knight-patches/src/dualsouls/HKDualScreen.Commands.Inspect.cs"),
                           ("mods-loadout/choice-kept", screens + "DsLoadoutScreen.cs"),
                           ("mods-loadout/choice-kept", screens + "DsLoadoutActions.cs"),
                           ("mods-loadout/choice-kept", screens + "DsLoadoutPresets.cs"),
                           ("mods-loadout/choice-kept", screens + "SsNativeLoadoutPresets.cs"),
                           ("mods-loadout/choice-kept", "tools/hollow-knight-patches/src/lower/HkCharmsScreen.cs"),
                           ("mods-loadout/choice-kept", "tools/hollow-knight-patches/src/lower/HkCharmPresets.cs"),
                           ("mods-loadout/choice-kept", "tools/hollow-knight-patches/src/lower/HkNativeCharmPresets.cs"),
                           ("save-marks/new-game", "tools/shared-patches/src/Port/SaveMarksHost.cs"),
                           ("save-marks/load", "tools/shared-patches/src/Port/SaveMarksHost.cs"),
                           ("save-marks/new-game", "tools/hollow-knight-patches/src/saves/HollowKnightSaveMarks.cs"),
                           ("save-marks/load", "tools/hollow-knight-patches/src/saves/HollowKnightSaveMarks.cs"),
                           ("save-marks/new-game", "tools/silksong-patches/src/saves/SilksongSaveMarks.cs"),
                           ("save-marks/load", "tools/silksong-patches/src/saves/SilksongSaveMarks.cs"),
                           ("cloud-saves/steam-upload", "tools/shared-patches/src/Port/SaveMarksHost.cs"),
                           ("page-map/view", screens + "SilksongFrameHost.cs"),
                           ("test-commands/tab", screens + "SilksongFrameHost.cs")):
            with self.subTest(check=name):
                feature, _ = parity.find(record, name)
                before = dict(repository.now)
                repository._past["build"] = {**before, file: "other"}
                self.assertEqual([file], parity.changed_since(repository, feature, "build"))

    def test_what_starts_and_runs_the_rows_and_pages_makes_them_stale(self):
        """Checked with the real files: nothing in a row or a page refers to what registers, ticks and draws it."""
        repository, features = parity.Repository(ROOT), parity.load(ROOT)["features"]
        drivers = {"tools/hollow-knight-patches/src/dualsouls/HKDualScreen.cs",
                   "tools/hollow-knight-patches/src/dualsouls/HKDualScreen.Shell.cs",
                   "tools/silksong-patches/src/dualscreen/DualScreenV2.cs",
                   "tools/silksong-patches/src/dualscreen/SilksongFrameHost.cs"}
        for feature in features:
            files = repository.deciding(feature).keys()
            with self.subTest(feature=feature["id"]):
                if feature["id"].startswith(("page-", "mods-")) or feature["id"] in ("collectibles", "loadout-presets"):
                    self.assertLessEqual(drivers, files)
                for tool in ("mod-weaver", "bundle-surgery"):
                    if any(name.startswith(f"tools/{tool}/") for name in files):
                        self.assertIn(f"tools/{tool}/Program.cs", files)

    def test_publishing_needs_the_check_and_a_dry_run_only_shows_it(self):
        workflow = WORKFLOW.read_text(encoding="utf-8")
        steps = re.split(r"\n      - ", workflow)
        gate = [i for i, step in enumerate(steps) if "tools/ci/parity.py check" in step]
        order = [i for i, step in enumerate(steps) if "publish_release.py check-order" in step]
        publish = [i for i, step in enumerate(steps) if "publish_release.py publish" in step]
        self.assertEqual((1, 1, 1), (len(gate), len(order), len(publish)))
        self.assertLess(max(gate[0], order[0]), publish[0])
        self.assertNotRegex(workflow, r"\n *gh release create")
        for index in (gate[0], order[0]):
            step = steps[index]
            self.assertNotIn("continue-on-error", step)
            self.assertNotRegex(step, r"\n        if:")
            self.assertIn('[[ "${{ inputs.dry_run }}" == "true" ]]', step)
            self.assertIn("exit 1", step)
        self.assertNotIn("parity", " ".join(re.findall(r"^      \w+:.*$", workflow.split("\njobs:")[0], re.M)))

    # A method that is only marked, and not listed, is never called on the device: there is no
    # Unity editor in this build to make the list. Hollow Knight's frame cap was lost that way.
    def test_every_startup_method_is_registered(self):
        for game in parity.GAMES:
            with self.subTest(game=game):
                entries = json.loads((ROOT / f"tools/{game}-patches/entrypoints.json").read_text(encoding="utf-8"))
                listed = {(entry["className"], entry["methodName"]) for entry in entries["entryPoints"]}
                marked = parity.startup_methods(ROOT, game)
                self.assertGreater(len(marked), 10)
                self.assertEqual(set(), listed - marked, "listed, but not in the source")
                self.assertEqual(set(), marked - listed, "marked, but never called")


if __name__ == "__main__":
    unittest.main()

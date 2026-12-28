import copy
import importlib.util
import io
import json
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


def commands(*names):
    cases = "".join(f'            case "{name}": return "";\n' for name in names)
    # The case after the method is one of a command's own words, not a command.
    return ("class Commands\n{\n    string RunCommand(string line)\n    {\n        switch (line)\n        {\n" + cases +
            '        }\n    }\n\n    string Other(string word)\n    {\n        switch (word)\n        {\n'
            '            case "nested": return "";\n        }\n    }\n}\n')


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
                 "looked_at": "PlayerData of Hollow Knight 1.5.12620"}]},
            {"id": "mods", "name": "Mods", "sources": ["tools/*/src/mods/*", "tools/*Commands.cs"], "checks": [
                self.verified("no-damage", rows=["damage=none"]), self.verified("damage", rows=["damage=vanilla"]),
                self.verified("speed", rows=["speed"]), self.verified("report", commands=["report"])]},
        ]}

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

    def check(self, feature, index=0):
        return self.record["features"][feature]["checks"][index]

    def found(self, record=None):
        return parity.problems(self.root, record or self.record)

    def assert_blocked(self, expected, record=None):
        found = self.found(record)
        self.assertTrue(any(expected in problem for problem in found), found)

    def run_gate(self):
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
        self.record = []
        self.assertEqual(1, self.run_gate())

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
        self.assert_blocked("mods/flash: names no row of hollow-knight")

    def test_the_same_row_offers_the_same_values_in_both_games(self):
        self.rows(HK, ("damage", ("vanilla", "none", "prevent_death")), ("speed", ("off", "on")))
        self.assert_blocked("row damage does not offer the same values in both games")
        self.assert_blocked("row damage of hollow-knight: no check for prevent_death")

    def test_a_check_cannot_name_what_does_not_exist(self):
        self.check(2, 2)["rows"] = ["speed", "gone"]
        self.assert_blocked("mods/speed: no game has the row gone")
        self.check(2, 0)["rows"] = ["damage=some"]
        self.assert_blocked("mods/no-damage: row damage has no value some")

    def test_a_row_that_both_games_have_is_not_in_one_only(self):
        self.check(1)["rows"] = ["speed"]
        self.assert_blocked("crest/locks: the other game has the row speed too")

    def test_a_command_of_one_game_needs_an_answer_too(self):
        self.put(parity.COMMANDS[HK], commands("report", "companion"))
        self.assertEqual({"report", "companion"}, parity.test_commands(self.root, HK))
        self.assert_blocked("command companion of hollow-knight belongs to no check")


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
        self.assertEqual({"commit": now, "game": "1.5.12620", "seen": text}, self.check(0)["verified"][HK])
        self.assertEqual([], self.found())

    def test_seen_refuses_what_it_cannot_enter(self):
        for line in ("rumble/gone: It was watched on the device.", "rumble/hits: yes", "crest/locks: It was watched there."):
            with self.subTest(line=line), self.assertRaises(SystemExit):
                parity.enter_seen(self.root, HK, self.built, [line])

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

    def test_what_was_never_seen_cannot_still_hold(self):
        del self.check(0)["verified"][SS]
        parity.save(self.root, self.record)
        self.put(RUMBLE.format(HK), "class B { }\n")
        with self.assertRaises(SystemExit):
            parity.still_holds(self.root, "Only a comment in the file changed.", ["rumble/hits"])


class ParityOfThisRepositoryTest(unittest.TestCase):
    def test_only_evidence_can_be_missing_from_the_record(self):
        record = parity.load(ROOT)
        # CI checks out a copy without the history, so the commits of the evidence are not looked at here.
        evidence = ("is not verified in", "changed since it was seen", "names no commit of this repository", "was seen in")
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
                self.assertLessEqual({"report", "companion", "mod", "newgame", "travel"}, names)
                self.assertTrue(names.isdisjoint({"give", "break"}))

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

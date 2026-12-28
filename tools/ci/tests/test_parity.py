import copy
import importlib.util
import json
import pathlib
import re
import tempfile
import unittest


ROOT = pathlib.Path(__file__).resolve().parents[3]
WORKFLOW = ROOT / ".github" / "workflows" / "release.yml"

_spec = importlib.util.spec_from_file_location("parity", ROOT / "tools" / "ci" / "parity.py")
parity = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(parity)

SEEN = "seen on the device, commit 0123456"


class ParityCheckTest(unittest.TestCase):
    def setUp(self):
        self._directory = tempfile.TemporaryDirectory()
        self.addCleanup(self._directory.cleanup)
        self.root = pathlib.Path(self._directory.name)
        for name in ("tools/hollow-knight-patches/src/Rumble.cs", "tools/silksong-patches/src/Rumble.cs",
                     "tools/silksong-patches/src/Crest.cs"):
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("class A { }\n", encoding="utf-8")
        self.record = {"features": [
            {"id": "rumble", "name": "Rumble", "sources": ["tools/*/src/Rumble.cs"],
             "verified": {"hollow-knight": SEEN, "silksong": SEEN}},
            {"id": "crest", "name": "Crest locks", "sources": ["tools/silksong-patches/src/Crest.cs"],
             "only_in": "silksong", "reason": "Hollow Knight has no crests, only charms.",
             "looked_at": "PlayerData and the inventory of 1.5.12620"},
        ]}
        self.write()
        parity.settle(self.root, ["rumble", "crest"])
        self.record = parity.load(self.root)

    def write(self):
        path = self.root / parity.RECORD
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(self.record), encoding="utf-8")

    def assert_blocked(self, expected, record=None):
        found = parity.problems(self.root, record or self.record)
        self.assertTrue(any(expected in problem for problem in found), found)

    def test_a_settled_record_passes(self):
        self.assertEqual([], parity.problems(self.root, self.record))

    def test_a_changed_source_makes_the_evidence_stale(self):
        (self.root / "tools/hollow-knight-patches/src/Rumble.cs").write_text("class B { }\n", encoding="utf-8")
        self.assert_blocked("rumble: its source changed")

    def test_a_removed_source_makes_the_evidence_stale(self):
        (self.root / "tools/hollow-knight-patches/src/Rumble.cs").unlink()
        self.assert_blocked("rumble: its source changed")

    def test_line_endings_of_a_checkout_do_not_matter(self):
        (self.root / "tools/silksong-patches/src/Crest.cs").write_bytes(b"class A { }\r\n")
        self.assertEqual([], parity.problems(self.root, self.record))

    def test_a_new_file_must_belong_to_a_feature(self):
        (self.root / "tools/silksong-patches/src/New.cs").write_text("class N { }\n", encoding="utf-8")
        self.assert_blocked("New.cs: belongs to no feature")

    def test_each_way_to_leave_a_feature_unsettled_blocks(self):
        def changed(index, **fields):
            record = copy.deepcopy(self.record)
            for name, value in fields.items():
                if value is None:
                    record["features"][index].pop(name, None)
                else:
                    record["features"][index][name] = value
            return record

        for expected, record in (
            ("not verified in hollow-knight", changed(0, verified={"silksong": SEEN})),
            ("not verified in silksong", changed(0, verified={"hollow-knight": SEEN, "silksong": "yes"})),
            ("not verified in hollow-knight", changed(0, verified=None)),
            ("still open", changed(0, open=["#129"])),
            ("does not say reason", changed(1, reason="")),
            ("does not say looked at", changed(1, looked_at=None)),
            ("only_in names no game", changed(1, only_in="neither")),
            ("both verified", changed(1, verified={"hollow-knight": SEEN, "silksong": SEEN})),
            ("unknown field deferred", changed(0, deferred="to the next release")),
            ("was never settled", changed(0, digest=None)),
            ("names no source files", changed(0, sources=[])),
            ("lists no features", {"features": []}),
        ):
            with self.subTest(expected=expected):
                self.assert_blocked(expected, record)

    def test_a_feature_without_evidence_cannot_be_settled(self):
        del self.record["features"][0]["verified"]
        self.write()
        with self.assertRaises(SystemExit):
            parity.settle(self.root, ["rumble"])


class ParityOfThisRepositoryTest(unittest.TestCase):
    def test_the_record_covers_every_source(self):
        found = parity.problems(ROOT, parity.load(ROOT))
        structural = [problem for problem in found if any(text in problem for text in (
            "belongs to no feature", "names no source", "unknown field", "repeated id"))]
        self.assertEqual([], structural)

    def test_publishing_needs_the_check_and_a_dry_run_only_shows_it(self):
        workflow = WORKFLOW.read_text(encoding="utf-8")
        steps = re.split(r"\n      - ", workflow)
        gate = [i for i, step in enumerate(steps) if "tools/ci/parity.py check" in step]
        publish = [i for i, step in enumerate(steps) if "gh release create \"" in step]
        self.assertEqual((1, 1), (len(gate), len(publish)))
        self.assertLess(gate[0], publish[0])
        step = steps[gate[0]]
        self.assertNotIn("continue-on-error", step)
        self.assertNotRegex(step, r"\n        if:")
        self.assertIn('elif [[ "${{ inputs.dry_run }}" == "true" ]]; then', step)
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

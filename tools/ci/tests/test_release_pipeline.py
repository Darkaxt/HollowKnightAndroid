import importlib.util
import pathlib
import tempfile
import unittest


ROOT = pathlib.Path(__file__).resolve().parents[3]
HELPER = ROOT / "tools" / "ci" / "release_contract.py"
WORKFLOW = ROOT / ".github" / "workflows" / "release.yml"


def load_helper():
    spec = importlib.util.spec_from_file_location("release_contract", HELPER)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"could not load {HELPER}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ReleasePipelineContractTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.contract = load_helper()

    def test_asset_discovery_accepts_only_the_exact_versioned_dual_souls_apk(self):
        with tempfile.TemporaryDirectory() as directory:
            build = pathlib.Path(directory)
            expected = build / "DualSouls-1.2.3.4.apk"
            expected.write_bytes(b"production")

            self.assertEqual(expected, self.contract.select_release_apk(build, "1.2.3.4"))

            (build / "emulator-test-app-debug.apk").write_bytes(b"lab")
            with self.assertRaisesRegex(ValueError, "unexpected APK"):
                self.contract.select_release_apk(build, "1.2.3.4")

    def test_asset_discovery_rejects_non_release_versions_and_missing_assets(self):
        with tempfile.TemporaryDirectory() as directory:
            build = pathlib.Path(directory)
            for version in ("0.1-lab", "latest", "1.2", "1.2.3", "1.2.3.4/other"):
                with self.subTest(version=version):
                    with self.assertRaisesRegex(ValueError, "version"):
                        self.contract.select_release_apk(build, version)
            with self.assertRaisesRegex(ValueError, "expected release APK"):
                self.contract.select_release_apk(build, "1.2.3.4")

    def test_a_version_is_the_upstream_release_and_our_count(self):
        for version, prerelease in (("2.5.0.1", False), ("2.5.0.1000", False), ("2.5.0.2-rc.1", True)):
            with self.subTest(version=version):
                self.assertEqual(prerelease, self.contract.is_prerelease(version))
        for version in ("", "2.5.0", "2.5.0.1.1", "2.5.0.01", "2.5.0.", "2.5.0.1-", "2.5.0-fork.1", "v2.5.0.1", "2.5.0.1\n"):
            with self.subTest(version=version):
                with self.assertRaisesRegex(ValueError, "version is invalid"):
                    self.contract.is_prerelease(version)

    def test_the_version_in_the_repository_is_valid(self):
        self.contract.parse_version((ROOT / "VERSION").read_text(encoding="utf-8").strip())

    def test_a_version_has_to_be_a_step_forward(self):
        old = ["1.0.3", "2.0.89", "2.0.90"]
        for version, published in (
            ("2.5.0.1", old),
            ("2.5.0.2", old + ["2.5.0.1"]),
            ("2.5.0.10", old + ["2.5.0.9"]),
            ("2.5.0.100", old + ["2.5.0.99", "2.5.0.9"]),
            ("2.5.0.1000", old + ["2.5.0.999"]),
            ("2.6.0.1", old + ["2.5.0.100"]),
            ("2.10.0.1", old + ["2.9.0.7"]),
            ("2.5.0.2-rc.1", old + ["2.5.0.1"]),
            ("2.5.0.2-rc.10", old + ["2.5.0.2-rc.9"]),
            ("2.5.0.2", old + ["2.5.0.2-rc.1"]),
            ("2.5.0.1", old + ["nightly"]),
        ):
            with self.subTest(version=version, published=published[-1]):
                self.contract.require_step_forward(version, published)
        for version, published, reason in (
            ("2.5.0.1", ["2.5.0.1"], "no step forward"),
            ("2.5.0.99", ["2.5.0.100"], "no step forward"),
            ("2.4.0.1", ["2.5.0.3"], "no step forward"),
            ("2.0.90.1", ["2.0.91"], "no step forward"),
            ("2.5.0.1-rc.1", ["2.5.0.1"], "no step forward"),
            ("2.5.0.2-rc.9", ["2.5.0.2-rc.10"], "no step forward"),
            ("2.5.0.2", old, "end in .1"),
            ("2.6.0.4", old + ["2.5.0.3"], "end in .1"),
            ("2.6.0.0", old + ["2.5.0.3"], "end in .1"),
        ):
            with self.subTest(version=version, published=published[-1]):
                with self.assertRaisesRegex(ValueError, reason):
                    self.contract.require_step_forward(version, published)

    def test_the_workflow_takes_the_version_rules_from_here(self):
        workflow = WORKFLOW.read_text(encoding="utf-8")
        self.assertIn('release_contract.py check-version "$version"', workflow)
        self.assertIn("publish_release.py check-order --version", workflow)

    def test_package_guard_rejects_the_lab_suffix(self):
        self.contract.require_production_package("io.github.darkaxt.dualsouls")
        for package_name in (
            "io.github.darkaxt.dualsouls.emutest",
            "io.github.darkaxt.dualsouls.debug",
            "com.jakobkhansen.silksong",
        ):
            with self.subTest(package_name=package_name):
                with self.assertRaisesRegex(ValueError, "production package"):
                    self.contract.require_production_package(package_name)

    def test_workflow_runs_only_on_github_hosted_runners_and_pins_the_signer(self):
        workflow = WORKFLOW.read_text(encoding="utf-8")
        self.assertNotIn("self-hosted", workflow)
        self.assertNotIn("compiler_runner", workflow)
        self.assertIn("runs-on: ubuntu-latest", workflow)
        self.assertIn("signing/hollowknightandroid-release.sha256", workflow)
        self.assertIn("verify_apk_signing.py", workflow)


if __name__ == "__main__":
    unittest.main()

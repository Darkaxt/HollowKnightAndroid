import importlib.util
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest
from unittest import mock


ROOT = pathlib.Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools" / "ci"))   # as when it runs as a script
_spec = importlib.util.spec_from_file_location("publish_release", ROOT / "tools" / "ci" / "publish_release.py")
release = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(release)

GIT = ["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false"]

VERSION = "2.5.0.1"
TAG = f"v{VERSION}"


class PublishReleaseTest(unittest.TestCase):
    """Real Git with a server beside the checkout; only GitHub's own part, `gh`, is played."""

    def setUp(self):
        directory = tempfile.TemporaryDirectory(ignore_cleanup_errors=True)
        self.addCleanup(directory.cleanup)
        self.addCleanup(os.chdir, os.getcwd())
        base = pathlib.Path(directory.name)
        self.server, self.work = base / "server.git", base / "work"
        subprocess.run([*GIT, "init", "-q", "--bare", str(self.server)], check=True)
        subprocess.run([*GIT, "init", "-q", "-b", "master", str(self.work)], check=True)
        os.chdir(self.work)
        self.git("remote", "add", "origin", str(self.server))
        self.commits = [self.commit() for _ in range(4)]
        self.releases, self.calls, self.lands_on = [], [], None

    def git(self, *arguments):
        return subprocess.run([*GIT, *arguments], check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True).stdout.strip()

    def commit(self):
        self.git("commit", "-q", "--allow-empty", "-m", "x")
        self.git("push", "-q", "origin", "HEAD:master")
        return self.git("rev-parse", "HEAD")

    def tag(self, name, commit, *annotated):
        self.git("tag", *annotated, name, commit)
        self.git("push", "-q", "origin", f"refs/tags/{name}")
        self.git("tag", "-d", name)

    def published(self, name, commit, draft=False, prerelease=False, annotated=()):
        self.tag(name, commit, *annotated)
        self.releases.append({"tag_name": name, "draft": draft, "prerelease": prerelease})

    def run_command(self, *command):
        if command[0] != "gh":
            return self.real_run(*command)
        self.calls.append(command[1:])
        if command[1] == "api":
            return json.dumps([self.releases[:1], self.releases[1:]])
        if command[1:3] == ("release", "create"):
            self.tag(command[3], self.lands_on or command[command.index("--target") + 1])
        return ""

    def main(self, *arguments, commit=None, checkout=None):
        commit = commit or self.commits[-1]
        self.git("checkout", "-q", "--detach", checkout or commit)
        self.real_run = release.run
        with mock.patch.object(release, "run", self.run_command), \
                mock.patch.dict(os.environ, {"GITHUB_SHA": commit, "GITHUB_REPOSITORY": "o/r"}), mock.patch("builtins.print"):
            release.main(arguments)

    def publish(self, *more, **where):
        self.main("publish", "--tag", TAG, "--notes", "notes.md", *more, "app.apk", **where)

    def created(self):
        return [call for call in self.calls if call[:2] == ("release", "create")]

    def test_the_tag_is_put_on_the_commit_that_was_built_though_the_branch_moved_on(self):
        self.published("v1", self.commits[0])
        built = self.commits[-1]
        self.commit()
        self.publish(commit=built)
        self.assertEqual(built, release.tag_commit(TAG))
        self.assertEqual(1, len(self.created()))
        self.assertNotIn("--prerelease", self.created()[0])
        self.assertIn("app.apk", self.created()[0])

    def test_a_prerelease_is_marked(self):
        self.publish("--prerelease")
        self.assertIn("--prerelease", self.created()[0])

    def test_an_old_run_cannot_publish_after_a_newer_release(self):
        for prerelease in (False, True):
            with self.subTest(prerelease=prerelease):
                self.releases.clear()
                self.published(f"v1.{prerelease}", self.commits[3], prerelease=prerelease)
                with self.assertRaisesRegex(SystemExit, "downgrade"):
                    self.main("check-order", "--version", VERSION, commit=self.commits[1])
                with self.assertRaisesRegex(SystemExit, "downgrade"):
                    self.publish(commit=self.commits[1])
        self.assertEqual([], self.created())

    def test_every_page_and_an_annotated_tag_count_and_the_same_number_is_no_upgrade(self):
        self.published("v0", self.commits[0])
        self.published("v1", self.commits[2], annotated=("-a", "-m", "x"))
        with self.assertRaisesRegex(SystemExit, "v1 is published with build number 3, and this commit has 3"):
            self.main("check-order", "--version", VERSION, commit=self.commits[2])
        self.main("check-order", "--version", VERSION, commit=self.commits[3])

    def test_a_version_that_is_no_step_forward_is_refused(self):
        self.published("v2.0.90", self.commits[0])
        self.main("check-order", "--version", VERSION)
        self.published("v2.5.0.2", self.commits[1])
        with self.assertRaisesRegex(SystemExit, "::error::version 2.5.0.1 is no step forward: 2.5.0.2 is published"):
            self.main("check-order", "--version", VERSION)
        with self.assertRaisesRegex(SystemExit, "no step forward"):
            self.publish()
        self.assertEqual([], self.created())

    def test_a_draft_does_not_count(self):
        self.published("v1", self.commits[3], draft=True)
        self.main("check-order", "--version", VERSION, commit=self.commits[1])

    def test_an_existing_tag_or_another_checkout_is_refused(self):
        with self.assertRaisesRegex(SystemExit, "the checkout is not"):
            self.publish(checkout=self.commits[0])
        self.tag(TAG, self.commits[0])
        with self.assertRaisesRegex(SystemExit, "exists already"):
            self.publish()
        self.assertEqual([], self.created())

    def test_a_tag_on_another_commit_takes_the_release_back(self):
        self.lands_on = self.commits[0]
        with self.assertRaisesRegex(SystemExit, "draft again"):
            self.publish()
        self.assertEqual(("release", "edit", TAG, "--draft"), self.calls[-1])


if __name__ == "__main__":
    unittest.main()

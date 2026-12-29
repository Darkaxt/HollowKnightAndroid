#!/usr/bin/env python3
"""The last step of a release: Android must see an upgrade, and the tag must be what was built.

  publish_release.py check-order --version V             run early, and again by publish
  publish_release.py publish --tag T --notes F [--prerelease] ASSET

check-order refuses a commit whose build number is not above that of every published release,
prereleases included. An old run that failed and is started again after a newer version came out
would otherwise ship an APK that Android calls a downgrade. It also refuses a version that is no
step forward from the published ones; release_contract.py has that rule.
"""
import argparse
import json
import os
import subprocess
import sys

import release_contract


def run(*command):
    return subprocess.run(command, check=True, stdout=subprocess.PIPE, text=True, encoding="utf-8").stdout


def git(*arguments):
    return run("git", "-c", "safe.directory=*", *arguments).strip()


def published_tags():
    pages = json.loads(run("gh", "api", "--paginate", "--slurp", f"repos/{os.environ['GITHUB_REPOSITORY']}/releases?per_page=100"))
    return [release["tag_name"] for page in pages for release in page if not release["draft"]]


def check_order(commit, version):
    """version_code.sh counts commits, so the number of a release follows from its tag."""
    git("fetch", "--quiet", "--force", "--tags", "origin")
    ours = int(git("rev-list", "--count", commit))
    tags = published_tags()
    for tag in tags:
        theirs = int(git("rev-list", "--count", f"refs/tags/{tag}^{{commit}}"))
        if theirs >= ours:
            raise SystemExit(f"::error::{tag} is published with build number {theirs}, and this commit has {ours}: "
                             "Android would refuse it as a downgrade. Release a commit made after it.")
    try:
        release_contract.require_step_forward(version, [tag.removeprefix("v") for tag in tags])
    except ValueError as error:
        raise SystemExit(f"::error::{error}")
    print(f"version {version} and build number {ours} are above all {len(tags)} published releases")


def tag_commit(tag):
    """What the tag is on the server, through an annotated tag to its commit; "" without one."""
    lines = [line.split("\t") for line in git("ls-remote", "origin", f"refs/tags/{tag}", f"refs/tags/{tag}^{{}}").splitlines()]
    found = {name: sha for sha, name in lines}
    return found.get(f"refs/tags/{tag}^{{}}") or found.get(f"refs/tags/{tag}", "")


def publish(commit, tag, asset, notes, prerelease):
    check_order(commit, tag.removeprefix("v"))
    if git("rev-parse", "HEAD") != commit:
        raise SystemExit(f"::error::the checkout is not {commit}")
    if tag_commit(tag):
        raise SystemExit(f"::error::{tag} exists already")
    # Without a target GitHub puts a new tag on the default branch as it is by now, which may have
    # moved on while this was building.
    run("gh", "release", "create", tag, asset, "--target", commit, "--title", tag, "--notes-file", notes,
        *(["--prerelease"] if prerelease else []))
    if tag_commit(tag) != commit:
        run("gh", "release", "edit", tag, "--draft")
        raise SystemExit(f"::error::{tag} points at '{tag_commit(tag)}', not at {commit}. The release is a draft again.")


def main(arguments=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    commands = parser.add_subparsers(dest="command", required=True)
    order = commands.add_parser("check-order")
    order.add_argument("--version", required=True)
    release = commands.add_parser("publish")
    release.add_argument("--tag", required=True)
    release.add_argument("--notes", required=True)
    release.add_argument("--prerelease", action="store_true")
    release.add_argument("asset")
    options = parser.parse_args(arguments)
    commit = os.environ["GITHUB_SHA"]
    if options.command == "check-order":
        check_order(commit, options.version)
    else:
        publish(commit, options.tag, options.asset, options.notes, options.prerelease)


if __name__ == "__main__":
    sys.exit(main())

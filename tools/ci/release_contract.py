#!/usr/bin/env python3
"""Fail-closed release version, artifact and package rules for GitHub Actions.

A version is `<upstream release we contain>.<n>`, such as 2.5.0.1. n starts at 1 with each newer
upstream release and has no upper limit. A -suffix (2.5.0.2-rc.1) makes it a prerelease.
"""

from __future__ import annotations

import argparse
import pathlib
import re


PRODUCTION_PACKAGE = "io.github.darkaxt.dualsouls"
_NUMBER = r"(?:0|[1-9][0-9]*)"
VERSION_PATTERN = re.compile(rf"({_NUMBER}(?:\.{_NUMBER}){{3}})(?:-([0-9A-Za-z.-]+))?")
# The releases up to 2.0.90 had three numbers.
OLD_VERSION_PATTERN = re.compile(r"([0-9]+(?:\.[0-9]+){2})(?:-([0-9A-Za-z.-]+))?")


def _order(match: re.Match) -> tuple:
    """Compares all parts as numbers; a prerelease comes before the release it is for."""
    numbers = tuple(int(part) for part in match[1].split("."))
    suffix = [(0, int(part), "") if part.isdigit() else (1, 0, part)
              for part in re.findall(r"[0-9]+|[^0-9.]+", match[2] or "")]
    return numbers + (0,) * (4 - len(numbers)), match[2] is None, suffix


def parse_version(version: str) -> re.Match:
    match = VERSION_PATTERN.fullmatch(version)
    if not match:
        raise ValueError(f"release version is invalid: {version!r}; expected four numbers such as 2.5.0.1, "
                         "optionally with a -suffix")
    return match


def is_prerelease(version: str) -> bool:
    return parse_version(version)[2] is not None


def require_step_forward(version: str, published: list[str]) -> None:
    """Published names in neither form say nothing about the order and are left out."""
    ours = _order(parse_version(version))
    upstream_known = False
    for name in published:
        current = VERSION_PATTERN.fullmatch(name)
        match = current or OLD_VERSION_PATTERN.fullmatch(name)
        if not match:
            continue
        theirs = _order(match)
        if theirs >= ours:
            raise ValueError(f"version {version} is no step forward: {name} is published")
        if current and theirs[0][:3] == ours[0][:3]:
            upstream_known = True
    if not upstream_known and ours[0][3] != 1:
        raise ValueError(f"version {version} is the first one for this upstream release, so it has to end in .1")


def select_release_apk(build_directory: pathlib.Path, version: str) -> pathlib.Path:
    parse_version(version)

    build_directory = pathlib.Path(build_directory)
    expected = build_directory / f"DualSouls-{version}.apk"
    apks = sorted(path for path in build_directory.glob("*.apk") if path.is_file())
    unexpected = [path for path in apks if path.name != expected.name]
    if unexpected:
        names = ", ".join(path.name for path in unexpected)
        raise ValueError(f"unexpected APK in release build directory: {names}")
    if not expected.is_file():
        raise ValueError(f"expected release APK is missing: {expected.name}")
    return expected


def require_production_package(package_name: str) -> None:
    if package_name != PRODUCTION_PACKAGE:
        raise ValueError(
            f"release APK is not the production package: {package_name!r}; "
            f"expected {PRODUCTION_PACKAGE!r}",
        )


def main() -> int:
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)

    version = commands.add_parser("check-version", help="prints whether the version is a prerelease")
    version.add_argument("version")

    select = commands.add_parser("select-apk")
    select.add_argument("--build-dir", required=True, type=pathlib.Path)
    select.add_argument("--version", required=True)

    package = commands.add_parser("check-package")
    package.add_argument("--package", required=True)

    args = parser.parse_args()
    try:
        if args.command == "check-version":
            print("true" if is_prerelease(args.version) else "false")
        elif args.command == "select-apk":
            print(select_release_apk(args.build_dir, args.version))
        else:
            require_production_package(args.package)
    except ValueError as error:
        parser.error(str(error))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

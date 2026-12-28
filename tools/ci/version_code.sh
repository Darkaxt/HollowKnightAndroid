#!/usr/bin/env bash
# Prints Android's versionCode for this checkout: the number of commits, above
# every code the releases up to 2.0.90 used (20090). Every release is a later
# commit, so it always installs as an update.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
run() { git -c safe.directory='*' -C "$root" "$@"; }
if [[ "$(run rev-parse --is-shallow-repository)" != "false" ]]; then
    echo "version_code.sh: this checkout has no full history to count" >&2
    exit 1
fi
echo $(( 1000000 + $(run rev-list --count HEAD) ))

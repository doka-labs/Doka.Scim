#!/usr/bin/env bash
#
# Purpose: check every Python script of the repository with ruff and pyright.
#
# Usage: eng/python-checks/run.sh
#
# Runs the ruff linter, the ruff formatter in check mode and pyright in strict mode with the settings of
# pyproject.toml. The tools are installed at their pinned versions into artifacts/python-checks, nothing globally.
# Needs Python 3.13 or later and Node.js. Every check runs; the script fails when one of them failed.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
source="$root/eng/python-checks"
tools="$root/artifacts/python-checks"

# WHY: A shell that loads nvm on first use has no npm on the PATH of its child processes until then.
if ! command -v npm >/dev/null; then
  echo "python-checks: npm is not on the PATH; install Node.js or, with nvm, run 'node --version' first" >&2
  exit 1
fi

mkdir -p "$tools"
python3 -m venv "$tools/venv"
"$tools/venv/bin/pip" install --quiet --disable-pip-version-check --require-hashes --only-binary :all: \
  -r "$source/requirements.txt"
cp "$source/package.json" "$source/package-lock.json" "$tools/"
npm ci --prefix "$tools" --ignore-scripts --no-audit --no-fund --silent

cd "$root"
failed=0
"$tools/venv/bin/ruff" check --no-cache . || failed=1
"$tools/venv/bin/ruff" format --no-cache --check . || failed=1
"$tools/node_modules/.bin/pyright" --project "$root" || failed=1
exit "$failed"

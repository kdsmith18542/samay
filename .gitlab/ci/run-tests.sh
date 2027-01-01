#!/usr/bin/env bash
# Runs every test project, writes one TRX per project and verifies each TRX contains tests and no
# failures. Kept independent of the build job so no bin/obj artifacts need to be passed around.
set -euo pipefail

cd "$(dirname "$0")/../.."

shopt -s nullglob
projects=(tests/*/*.fsproj)
if [ "${#projects[@]}" -eq 0 ]; then
  echo "test gate: no test projects found under tests/*/*.fsproj" >&2
  exit 1
fi

rm -rf artifacts/test-results

for project in "${projects[@]}"; do
  name="$(basename "$project" .fsproj)"
  echo "== testing $name"
  dotnet test "$project" -c Release \
    --results-directory "artifacts/test-results/$name" \
    --logger "trx;LogFileName=gate.trx" \
    --logger "console;verbosity=normal"
done

status=0
for project in "${projects[@]}"; do
  name="$(basename "$project" .fsproj)"
  trx="artifacts/test-results/$name/gate.trx"
  if [ ! -s "$trx" ]; then
    echo "test gate: FAIL: missing $trx" >&2
    status=1
    continue
  fi
  counters="$(grep -o '<Counters [^>]*>' "$trx" | head -n 1 || true)"
  total="$(printf '%s' "$counters" | sed -n 's/.* total="\([0-9][0-9]*\)".*/\1/p')"
  failed="$(printf '%s' "$counters" | sed -n 's/.* failed="\([0-9][0-9]*\)".*/\1/p')"
  if [ -z "$total" ] || [ -z "$failed" ]; then
    echo "test gate: FAIL: cannot read counters from $trx" >&2
    status=1
    continue
  fi
  if [ "$total" -le 0 ]; then
    echo "test gate: FAIL: $name ran no tests" >&2
    status=1
    continue
  fi
  if [ "$failed" -ne 0 ]; then
    echo "test gate: FAIL: $name reported $failed failed tests" >&2
    status=1
    continue
  fi
  echo "ok  $name: $total tests, 0 failed"
done

if [ "$status" -ne 0 ]; then
  exit 1
fi
echo "test gate: passed"

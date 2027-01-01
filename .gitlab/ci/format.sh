#!/usr/bin/env bash
# Whitespace and line-ending gate for Samay. Checks tracked text files outside legacy/.
# F# code formatting itself is not automated: dotnet format does not format F# and the repository
# has no Fantomas tool manifest yet. See docs/development.md.
set -euo pipefail

cd "$(dirname "$0")/../.."

status=0

if matches="$(git grep -nI -E '[[:blank:]]+$' -- . ':(exclude)legacy/**')"; then
  echo "format: FAIL: trailing whitespace found:" >&2
  printf '%s\n' "$matches" >&2
  status=1
else
  echo "ok  no trailing whitespace in tracked text files"
fi

bad_eol="$(git ls-files --eol -- . ':(exclude)legacy/**' | awk '$1 == "i/crlf" || $1 == "i/mixed" { print }')"
if [ -n "$bad_eol" ]; then
  echo "format: FAIL: CRLF or mixed line endings in the git index:" >&2
  printf '%s\n' "$bad_eol" >&2
  status=1
else
  echo "ok  tracked text files use LF line endings"
fi

missing_newline=()
while IFS= read -r -d '' file; do
  if [ -s "$file" ]; then
    last_byte="$(tail -c 1 -- "$file" | od -An -t u1 | tr -d '[:space:]')"
    if [ "$last_byte" != "10" ]; then
      missing_newline+=("$file")
    fi
  fi
done < <(git grep -Ilz -e '^' -- . ':(exclude)legacy/**')

if [ "${#missing_newline[@]}" -ne 0 ]; then
  echo "format: FAIL: files without a final newline:" >&2
  printf '  %s\n' "${missing_newline[@]}" >&2
  status=1
else
  echo "ok  tracked text files end with a newline"
fi

echo "note: F# code formatting (Fantomas) is not configured; checked whitespace and line endings only"

if [ "$status" -ne 0 ]; then
  echo "format: $status check group(s) failed" >&2
  exit 1
fi
echo "format: passed"

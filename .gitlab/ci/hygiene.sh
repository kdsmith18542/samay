#!/usr/bin/env bash
# Repository hygiene gate for Samay. Runs without building, restoring or testing the solution.
set -euo pipefail

cd "$(dirname "$0")/../.."

failures=0
fail() {
  echo "hygiene: FAIL: $*" >&2
  failures=$((failures + 1))
}
ok() {
  echo "ok  $*"
}

required_files=(
  .gitattributes
  .gitlab/ci/gate.yml
  .gitlab/ci/README.md
  SECURITY.md
  CHANGELOG.md
  Directory.Build.props
  Samay.sln
  docs/ARCHITECTURE.md
  docs/DEPLOYMENT.md
  docs/PLAN.md
  docs/development.md
)

missing=0
for file in "${required_files[@]}"; do
  if [ -f "$file" ]; then
    ok "file $file"
  else
    fail "missing required file: $file"
    missing=1
  fi
done
if [ "$missing" -ne 0 ]; then
  echo "hygiene: $failures check(s) failed" >&2
  exit 1
fi

# Version in Directory.Build.props must have a matching changelog heading.
version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' Directory.Build.props | head -n 1 | tr -d '[:space:]')"
if [ -z "$version" ]; then
  fail "Directory.Build.props has no <Version>"
elif grep -Fq "## [$version]" CHANGELOG.md; then
  ok "CHANGELOG.md has an entry for $version"
else
  fail "CHANGELOG.md has no '## [$version]' heading for Directory.Build.props Version $version"
fi

# TargetFramework must agree with a digest-pinned SDK image in the gate.
tfm="$(sed -n 's/.*<TargetFramework>\([^<]*\)<\/TargetFramework>.*/\1/p' Directory.Build.props | head -n 1 | tr -d '[:space:]')"
case "$tfm" in
  net[0-9]*.[0-9]*) ;;
  *)
    fail "unexpected TargetFramework in Directory.Build.props: '$tfm'"
    tfm=""
    ;;
esac

image_lines="$(grep -nE '^[[:space:]]*image:[[:space:]]*mcr\.microsoft\.com/dotnet/sdk' .gitlab/ci/gate.yml || true)"
if [ -z "$image_lines" ]; then
  fail ".gitlab/ci/gate.yml has no mcr.microsoft.com/dotnet/sdk image"
else
  unpinned="$(printf '%s\n' "$image_lines" | grep -vE '@sha256:[0-9a-f]{64}[[:space:]]*$' || true)"
  if [ -n "$unpinned" ]; then
    fail "unpinned .NET SDK image in .gitlab/ci/gate.yml: $unpinned"
  else
    ok "gate image is pinned by sha256 digest"
  fi
fi

if [ -n "$tfm" ]; then
  sdk_tag="${tfm#net}"
  if grep -Fq "mcr.microsoft.com/dotnet/sdk:${sdk_tag}@sha256:" .gitlab/ci/gate.yml; then
    ok "gate image matches TargetFramework $tfm"
  else
    fail ".gitlab/ci/gate.yml does not use mcr.microsoft.com/dotnet/sdk:${sdk_tag}@sha256:... for TargetFramework $tfm"
  fi
fi

# .gitattributes must keep LF for shell scripts and normalize text.
if grep -Fq '* text=auto eol=lf' .gitattributes && grep -Fq '*.sh text eol=lf' .gitattributes; then
  ok ".gitattributes sets LF normalization and LF for shell scripts"
else
  fail ".gitattributes is missing LF normalization rules"
fi

# Samay.sln must contain exactly the expected modular projects and no retired code.
expected_projects="$(printf '%s\n' \
  "src/Samay.Agent/Samay.Agent.fsproj" \
  "src/Samay.Cli/Samay.Cli.fsproj" \
  "src/Samay.Core/Samay.Core.fsproj" \
  "src/Samay.Mcp/Samay.Mcp.fsproj" \
  "src/Samay.Memory/Samay.Memory.fsproj" \
  "src/Samay.Providers/Samay.Providers.fsproj" \
  "src/Samay.Tools/Samay.Tools.fsproj" \
  "tests/Samay.Core.Tests/Samay.Core.Tests.fsproj" \
  "tests/Samay.Mcp.Tests/Samay.Mcp.Tests.fsproj" \
  "tests/Samay.Memory.Tests/Samay.Memory.Tests.fsproj" \
  | sort -u)"
actual_projects="$(grep -oE '"[^"]+\.fsproj"' Samay.sln | tr -d '"' | tr '\\' '/' | sort -u || true)"

if [ "$actual_projects" = "$expected_projects" ]; then
  ok "Samay.sln contains the 7 source and 3 test projects"
else
  fail "Samay.sln project list differs from the expected modular projects"
  diff <(printf '%s\n' "$expected_projects") <(printf '%s\n' "$actual_projects") >&2 || true
fi

if grep -niE 'legacy|Samay\.Api|vscode' Samay.sln >/dev/null; then
  fail "Samay.sln references retired code (legacy/, Samay.Api or the VS Code extension)"
else
  ok "Samay.sln does not reference retired code"
fi

while IFS= read -r project; do
  if [ -f "$project" ]; then
    :
  else
    fail "solution references a missing project file: $project"
  fi
done <<< "$expected_projects"

# No build output, packages or binaries should be tracked.
if command -v git >/dev/null 2>&1 && git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  tracked_bad="$(git ls-files | grep -E '(^|/)(bin|obj|TestResults|artifacts|node_modules|\.nuget)/|\.(nupkg|snupkg|trx|dll|exe|pdb)$' || true)"
  if [ -n "$tracked_bad" ]; then
    fail "tracked build artifacts found:"
    printf '%s\n' "$tracked_bad" >&2
  else
    ok "no build output, packages or binaries are tracked by git"
  fi
else
  echo "hygiene: note: not a git checkout, skipping tracked-artifact check"
fi

if [ "$failures" -ne 0 ]; then
  echo "hygiene: $failures check(s) failed" >&2
  exit 1
fi
echo "hygiene: passed"

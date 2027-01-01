#!/usr/bin/env bash
# Checks that a folder holds exactly the seven Samay packages, with the right files and metadata.
#
#   bash tests/package-test.sh artifacts/packages
set -euo pipefail

packages=$(cd "$1" && pwd)
cd "$(dirname "$0")/.."
fail() { echo "FAIL: $1"; exit 1; }

version=$(dotnet msbuild src/Samay.Core -getProperty:Version)
libraries=(Samay.Agent Samay.Core Samay.Mcp Samay.Memory Samay.Providers Samay.Tools)
diff <(ls "$packages" | LC_ALL=C sort) <(printf "%s.$version.nupkg\n" "${libraries[@]}" Samay.Cli | LC_ALL=C sort) ||
  fail "Expected only the seven Samay packages at version $version."

nuspec=$(mktemp)
trap 'rm -f "$nuspec"' EXIT
has() { grep -qF -- "$1" "$nuspec" || fail "$p lacks $1"; }
for id in "${libraries[@]}" Samay.Cli; do
  p=$packages/$id.$version.nupkg
  files=$(unzip -Z1 "$p")
  for extra in README.md THIRD-PARTY-NOTICES.md; do
    grep -qxF "$extra" <<< "$files" || fail "$p lacks $extra"
  done
  for tfm in net10.0 net11.0; do
    if [ "$id" = Samay.Cli ]; then
      expected=(samay.dll samay.deps.json samay.runtimeconfig.json DotnetToolSettings.xml "${libraries[@]/%/.dll}")
      for f in "${expected[@]}"; do grep -qxF "tools/$tfm/any/$f" <<< "$files" || fail "$p lacks tools/$tfm/any/$f"; done
    else
      diff <(grep "^lib/$tfm/.*\.dll$" <<< "$files") <(echo "lib/$tfm/$id.dll") || fail "$p has the wrong libraries for $tfm."
    fi
  done
  unzip -p "$p" '*.nuspec' > "$nuspec"
  has "<id>$id</id>"
  has "<version>$version</version>"
  has '<authors>grywrm</authors>'
  has '<license type="expression">MIT</license>'
  has 'url="https://github.com/kdsmith18542/samay"'
  has "commit=\"$(git rev-parse HEAD)\""
  echo "ok   $id"
done

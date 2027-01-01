# Samay GitLab CI gate

This directory holds the opt-in conformance gate for Samay. It is new and does not edit the
existing `.gitlab-ci.yml`; wire it in when the working tree is ready to commit.

## Files

| File | Purpose |
| --- | --- |
| `gate.yml` | GitLab CI jobs (include file) plus default `workflow:` rules. No `stages:` |
| `hygiene.sh` | required files, version/changelog, SDK/TFM pin, solution projects, tracked artifacts |
| `format.sh` | trailing whitespace, CRLF/mixed index line endings, final newlines |
| `run-tests.sh` | runs each test project, writes one TRX per project, checks tests ran and none failed |
| `check-packages.fsx` | verifies exact package set, nuspec metadata, TFM/assets/tool entry; writes `SHA256SUMS` |
| `conformance.fsx` | installs nothing itself; runs the installed `samay` tool and checks CLI + MCP stdio |

## Enabling it

`.gitlab-ci.yml` already defines `stages: [build, test, package]`, which the gate jobs use. Add
the include near the top of `.gitlab-ci.yml`:

```yaml
include:
  - local: .gitlab/ci/gate.yml
```

Then run a pipeline (or open a merge request).

`gate.yml` includes default top-level `workflow: rules` so only one pipeline runs per branch or
merge request (plus tag pipelines):

```yaml
workflow:
  rules:
    - if: '$CI_PIPELINE_SOURCE == "merge_request_event"'
    - if: '$CI_COMMIT_BRANCH && $CI_OPEN_MERGE_REQUESTS'
      when: never
    - if: '$CI_COMMIT_BRANCH'
    - if: '$CI_COMMIT_TAG'
    - when: never
```

If `.gitlab-ci.yml` defines its own `workflow:`, the main file takes precedence; keep these rules
there (or updated equivalents) so branch + merge request pipelines stay deduplicated. The gate
jobs also carry matching job-level `rules` (merge request, branch and tag pipelines), so they stay
dormant in other pipeline sources. They require no runner tags: any Linux Docker runner that can
pull from `mcr.microsoft.com` works.

## Jobs

| Job | Stage | Needs | Checks | Artifacts |
| --- | --- | --- | --- | --- |
| `gate:hygiene` | `build` | none | `hygiene.sh` | none |
| `gate:format` | `build` | none | `format.sh` | none |
| `gate:build` | `build` | none | restore + Release build | `src/*/bin/Release/net11.0/` (1 day) |
| `gate:test` | `test` | `gate:build` | `run-tests.sh`: all test projects, TRX checks | `artifacts/test-results/*/gate.trx` (1 week) |
| `gate:package` | `package` | `gate:build`, `gate:test`, `gate:hygiene`, `gate:format` | pack, `check-packages.fsx`, `SHA256SUMS` | `artifacts/packages/` (1 month) |
| `gate:conformance` | `package` | `gate:package` | `sha256sum -c`, local tool install, `conformance.fsx` | none |

`gate:package` and `gate:conformance` share the `package` stage and use a same-stage `needs`
dependency (GitLab 14.2+). `gate:conformance` downloads only the `artifacts/packages/` artifact
from `gate:package`.

The gate never publishes packages. `SHA256SUMS` contains lowercase SHA-256 hashes in
`sha256sum -c` format.

## Image digest

All gate jobs use one image, pinned by multi-architecture manifest-list digest:

```text
mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831
```

Checked 2026-12-31: .NET SDK 11.0.101 on Ubuntu 26.04; includes `git`, `bash`, `curl` and
coreutils (no `unzip`, which is why package inspection uses `dotnet fsi` and
`System.IO.Compression`).

To update after a new SDK servicing image is released:

```bash
curl -fsSI -H 'Accept: application/vnd.docker.distribution.manifest.list.v2+json' \
  https://mcr.microsoft.com/v2/dotnet/sdk/manifests/11.0 | grep -i docker-content-digest
```

Put the new `sha256:...` value on the `image:` line in `gate.yml`. `hygiene.sh` fails if the image
is not digest-pinned or does not match the `TargetFramework` in `Directory.Build.props`.

## .NET versions

Samay targets `net11.0` only (`Directory.Build.props`, packages and tests). A .NET 10 SDK job
would fail with `NETSDK1045`, so the gate deliberately has one Linux .NET 11 leg. To add .NET 10,
multi-target the libraries first and then add a parallel job with a digest-pinned
`mcr.microsoft.com/dotnet/sdk:10.0` image. See [docs/development.md](../../docs/development.md#why-there-is-no-net-10-leg).

## Replacing the old jobs

The existing `.gitlab-ci.yml` still defines `dotnet-build`, `dotnet-test` and `nuget-pack`. Once
the gate jobs pass on a pipeline:

1. Remove those three jobs (and the now-unused `stages`, `variables` and `default` blocks).
2. Keep `include: - local: .gitlab/ci/gate.yml` and the `stages:` list (`build`, `test`,
   `package`). If you copy the `workflow:` rules into `.gitlab-ci.yml`, keep them equivalent to
   the ones in `gate.yml`.
3. Do not carry over the old `reports:junit` entry for TRX files; GitLab expects JUnit XML, not
   TRX. The gate uploads TRX as a plain artifact.

The old `dotnet-test` job also relies on build artifacts that do not include `tests/*/bin/`, so
its `--no-build` step can fail. The gate's test job builds the test projects itself.

## Running the checks locally

Run these after committing the files, so `git ls-files`/`git grep` see them:

```bash
bash .gitlab/ci/hygiene.sh
bash .gitlab/ci/format.sh

dotnet restore Samay.sln
dotnet build Samay.sln -c Release --no-restore -p:ContinuousIntegrationBuild=true
bash .gitlab/ci/run-tests.sh

dotnet pack Samay.sln -c Release -p:ContinuousIntegrationBuild=true -o artifacts/packages
dotnet fsi .gitlab/ci/check-packages.fsx artifacts/packages
cat artifacts/packages/SHA256SUMS

version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' Directory.Build.props | head -n 1 | tr -d '[:space:]')"
(cd artifacts/packages && sha256sum -c SHA256SUMS)
rm -rf artifacts/tool
dotnet tool install Samay.Cli --version "$version" --source "$PWD/artifacts/packages" --tool-path artifacts/tool --no-http-cache
dotnet fsi .gitlab/ci/conformance.fsx artifacts/tool/samay
```

## Limits

- The format gate checks whitespace and line endings, not F# style; no Fantomas manifest or
  `.editorconfig` exists yet.
- TRX files are artifacts only; no JUnit test report or coverage threshold is configured.
- The gate runs on Linux containers and checks deterministic offline paths; it does not exercise a
  real model or embedding server.
- `legacy/` is excluded from checks by design; it is not built, tested or shipped.

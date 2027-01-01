# Development

This page covers the repository layout, building and testing locally, the GitLab CI gate, packaging
and known limitations. For product scope see [PLAN.md](PLAN.md); for module contracts see
[ARCHITECTURE.md](ARCHITECTURE.md); for offline installation see [DEPLOYMENT.md](DEPLOYMENT.md).

## Layout

| Path | Contents |
| --- | --- |
| `Samay.sln` | solution with 7 source projects and 3 test projects |
| `Directory.Build.props` | shared settings: `net11.0`, version `0.1.0`, MIT license expression, not packable by default |
| `src/Samay.Core` | domain model, ports, configuration, task engine, tool registry, agent loop, formatting |
| `src/Samay.Memory` | SQLite store, hybrid search, workflows, failures, audit log, offline hash embedder |
| `src/Samay.Providers` | OpenAI-compatible, Anthropic, HTTP embeddings and mock clients |
| `src/Samay.Tools` | workspace-confined file tools, read-only git, opt-in shell, code scan |
| `src/Samay.Agent` | composition root, memory tools, project indexer and code chunks |
| `src/Samay.Mcp` | MCP server library (JSON-RPC 2.0 over newline-delimited stdio) |
| `src/Samay.Cli` | the `samay` dotnet tool |
| `tests/` | xUnit projects `Samay.Core.Tests`, `Samay.Memory.Tests` and `Samay.Mcp.Tests` |
| `.gitlab/ci/` | GitLab CI gate (`gate.yml`), helper scripts and [CI notes](../.gitlab/ci/README.md) |
| `docs/` | architecture, offline deployment, plan and this page |
| `legacy/` | retired code kept for reference; not in `Samay.sln`, not built, tested or shipped |

## Requirements

- .NET 11 SDK (11.0.101 or later). CI uses `mcr.microsoft.com/dotnet/sdk:11.0`, pinned by digest.
- Bash and `git` for the CI helper scripts.
- No Docker, GPU, model server or external network service is needed to build, test or run the
  conformance checks. The agent needs an OpenAI-compatible server or the `--mock` provider.

Only `net11.0` is targeted. The .NET 10 SDK cannot build this solution (`NETSDK1045`); see
[Why there is no .NET 10 leg](#why-there-is-no-net-10-leg).

## Build and test

```bash
dotnet restore Samay.sln
dotnet build Samay.sln -c Release --no-restore
dotnet test Samay.sln -c Release
```

Run one test project:

```bash
dotnet test tests/Samay.Core.Tests/Samay.Core.Tests.fsproj -c Release
```

Run the CLI from source without a model server:

```bash
dotnet run --project src/Samay.Cli -- doctor --mock --data-dir /tmp/samay-dev
dotnet run --project src/Samay.Cli -- memory add "Note" "Stored locally" --db /tmp/samay-dev/samay.db
```

The MCP server is described in the [README](../README.md#mcp-memory-server). The tests use
temporary SQLite files and the mock provider; they do not call remote services.

## Formatting and repository hygiene

The code is F# and is currently formatted by hand. `dotnet format` does not format F# and the
repository has no `.editorconfig` or `.config/dotnet-tools.json`, so no F# formatter version is
pinned yet.

`.gitlab/ci/format.sh` (the `gate:format` job) checks tracked text files outside `legacy/` for:

- trailing whitespace
- CRLF or mixed line endings in the Git index
- a missing final newline

[`.gitattributes`](../.gitattributes) normalizes text files to LF and marks binary files so these
checks stay consistent across operating systems.

To adopt Fantomas later: add `.editorconfig` with `fsharp_*` settings, add
`.config/dotnet-tools.json` pinned to a Fantomas version, format the tree once, and extend
`.gitlab/ci/format.sh` to run `dotnet tool restore && dotnet fantomas --check src tests`.

`.gitlab/ci/hygiene.sh` (the `gate:hygiene` job) checks that:

- the required repository files exist (`.gitattributes`, `SECURITY.md`, `CHANGELOG.md`,
  `docs/development.md`, the other docs, the solution and `Directory.Build.props`)
- the `Version` in `Directory.Build.props` has a matching `## [<version>]` heading in `CHANGELOG.md`
- the `TargetFramework` in `Directory.Build.props` matches a digest-pinned SDK image in
  `.gitlab/ci/gate.yml`
- `Samay.sln` contains exactly the expected 7 source and 3 test projects, all present on disk, and
  no reference to `legacy/`, `Samay.Api` or the retired VS Code extension
- no build output (`bin/`, `obj/`, `TestResults/`, `artifacts/`, `node_modules/`) or package or
  binary files are tracked by Git

## GitLab CI gate

The gate lives in [`.gitlab/ci/gate.yml`](../.gitlab/ci/gate.yml). It defines jobs only (no
`stages`), uses the `build`, `test` and `package` stages already defined in `.gitlab-ci.yml`, and
provides default top-level `workflow: rules` so only one pipeline runs per branch or merge request
(plus tag pipelines). To enable it, add this near the top of `.gitlab-ci.yml`:

```yaml
include:
  - local: .gitlab/ci/gate.yml
```

The existing `.gitlab-ci.yml` jobs (`dotnet-build`, `dotnet-test`, `nuget-pack`) keep running until
they are removed. Once the gate is green, delete them so only the gate runs.

The default workflow rules in `gate.yml` are:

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
there (or updated equivalents) so duplicate branch and merge request pipelines stay disabled.

### Jobs

All gate jobs extend `.gate-base`: the same images, NuGet cache, variables, `interruptible: true`
and rules (run on merge request, branch and tag pipelines; never otherwise).

| Job | Stage | Needs | What it does | Artifacts |
| --- | --- | --- | --- | --- |
| `gate:hygiene` | `build` | none | runs `.gitlab/ci/hygiene.sh` | none |
| `gate:format` | `build` | none | runs `.gitlab/ci/format.sh` (whitespace, line endings, final newlines) | none |
| `gate:build` | `build` | none | `dotnet restore` and Release build with `ContinuousIntegrationBuild=true` | `src/*/bin/Release/net11.0/`, 1 day |
| `gate:test` | `test` | `gate:build` | runs every `tests/*/*.fsproj` with TRX logging, checks each TRX has tests and zero failures | `artifacts/test-results/*/gate.trx`, 1 week |
| `gate:package` | `package` | `gate:build`, `gate:test`, `gate:hygiene`, `gate:format` | packs the solution, checks package names and contents, writes `SHA256SUMS` | `artifacts/packages/`, 1 month |
| `gate:conformance` | `package` | `gate:package` | verifies `SHA256SUMS`, installs `Samay.Cli` from the local packages, runs CLI and MCP stdio checks | none |

`gate:package` and `gate:conformance` are in the same stage with a same-stage `needs` dependency
(GitLab 14.2+); the conformance job downloads the package artifact from `gate:package`.

### Image pinning

Every gate job uses the same multi-architecture (linux/amd64, linux/arm64, linux/arm/v7) image:

```text
mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831
```

The digest was checked on 2026-12-31 and resolves to .NET SDK 11.0.101 on Ubuntu 26.04. Tags move
when Microsoft ships a new SDK image; a digest does not. To update it, get the current digest for
the tag and change the `image:` line in `.gitlab/ci/gate.yml`:

```bash
curl -fsSI -H 'Accept: application/vnd.docker.distribution.manifest.list.v2+json' \
  https://mcr.microsoft.com/v2/dotnet/sdk/manifests/11.0 | grep -i docker-content-digest
```

`gate:hygiene` fails if the image in `gate.yml` is not pinned by digest or does not match the
`TargetFramework` major/minor version.

### Why there is no .NET 10 leg

`Directory.Build.props` sets `<TargetFramework>net11.0</TargetFramework>`, and the packages and
test projects target that single framework (including `Microsoft.Data.Sqlite` 11.0.1). A .NET 10
SDK job would fail with `NETSDK1045`. Adding .NET 10 is a code change, not a CI change: multi-target
the libraries in `Directory.Build.props` (`net10.0;net11.0`), confirm every package supports
`net10.0`, then add a parallel gate job using a digest-pinned `mcr.microsoft.com/dotnet/sdk:10.0`
image. Until then the gate runs a single Linux .NET 11 leg; no Windows or macOS legs are defined.

### Existing `.gitlab-ci.yml` jobs

The legacy jobs duplicate the gate and have two known problems that the gate avoids:

- `dotnet-test` needs `dotnet-build`, but `dotnet-build` only uploads `src/*/bin/Release/net11.0/`.
  Built test assemblies under `tests/*/bin/` are not passed to the test job, so `--no-build` can
  fail there. The gate test job builds and runs the tests in its own job.
- `dotnet-test` lists `tests/*/TestResults/results.trx` under `reports:junit`. GitLab's test report
  parser expects JUnit XML, not TRX. The gate uploads TRX as a plain artifact; adding a JUnit
  logger package such as `JunitXml.TestLogger` to the test projects later would enable the test
  report widget.

### Test results and packages

- `gate:test` writes one `gate.trx` per test project under `artifacts/test-results/<project>/` and
  checks each has at least one test and zero failures. TRX is uploaded as a plain artifact, not a
  JUnit report.
- `gate:package` runs `dotnet pack Samay.sln -c Release -p:ContinuousIntegrationBuild=true -o
  artifacts/packages`, then `check-packages.fsx` (see [Packaging](#packaging)) and writes
  `SHA256SUMS`.
- `gate:conformance` runs `sha256sum -c SHA256SUMS`, installs `Samay.Cli` from
  `artifacts/packages` into `artifacts/tool` with `--source` restricted to that folder, and runs
  `conformance.fsx`.

The same scripts can be run locally after a normal build or pack; see
[`.gitlab/ci/README.md`](../.gitlab/ci/README.md) for the exact commands.

## Packaging

Version, license, authors and target framework come from `Directory.Build.props`. Tests and
`legacy/` are not packable; the solution produces exactly these seven packages:

| Package ID | Project | Kind and contents |
| --- | --- | --- |
| `Samay.Core` | `src/Samay.Core` | library: `lib/net11.0/Samay.Core.dll` |
| `Samay.Memory` | `src/Samay.Memory` | library: `lib/net11.0/Samay.Memory.dll` |
| `Samay.Providers` | `src/Samay.Providers` | library: `lib/net11.0/Samay.Providers.dll` |
| `Samay.Tools` | `src/Samay.Tools` | library: `lib/net11.0/Samay.Tools.dll` |
| `Samay.Agent` | `src/Samay.Agent` | library: `lib/net11.0/Samay.Agent.dll` |
| `Samay.Mcp` | `src/Samay.Mcp` | library: `lib/net11.0/Samay.Mcp.dll` |
| `Samay.Cli` | `src/Samay.Cli` | dotnet tool, command `samay`, assembly `samay.dll` under `tools/net11.0/any/` |

Local pack and checks:

```bash
dotnet pack Samay.sln -c Release -p:ContinuousIntegrationBuild=true -o artifacts/packages
dotnet fsi .gitlab/ci/check-packages.fsx artifacts/packages
cat artifacts/packages/SHA256SUMS
```

`check-packages.fsx` fails unless:

- the folder contains exactly the seven `.nupkg` files at the version in `Directory.Build.props`,
  and no `.snupkg`
- each `.nuspec` has the matching `id`, `version` and MIT `license` expression
- each library contains `lib/net11.0/<PackageId>.dll`
- the tool contains `tools/net11.0/any/samay.dll`, `samay.runtimeconfig.json`, `samay.deps.json`,
  `DotnetToolSettings.xml` with the `samay` command, and the referenced `Samay.*.dll` assemblies

It also writes `SHA256SUMS` (lowercase SHA-256, two spaces, file name).

Install the tool from the local packages and run the conformance checks:

```bash
dotnet tool install Samay.Cli --version 0.1.0 --source "$PWD/artifacts/packages" \
  --tool-path artifacts/tool --no-http-cache
dotnet fsi .gitlab/ci/conformance.fsx artifacts/tool/samay
```

`conformance.fsx` checks:

- `samay --version` prints `samay <Version>` and `samay --help` lists the documented commands
- `samay init` writes a config file, and `samay doctor --mock` creates and reaches a SQLite database
  offline
- `samay memory add` and `samay memory search` round-trip a memory through SQLite
- MCP over stdio: `initialize` reports `serverInfo.name = "samay"` and the expected version, the
  protocol is 2025-06-18, `tools/list` returns the eleven documented tools, `tools/call` stores,
  searches and bundles a memory (`memory_store`, `memory_search`, `project_context`), `ping`
  succeeds, unknown methods return `-32601`, unknown tools return `-32602`, stdout contains only
  JSON-RPC lines (one per request with an id), and diagnostics go to stderr

Version bumps: change `Version` in `Directory.Build.props` and add the matching heading to
`CHANGELOG.md`. Keep the CLI and MCP version strings in sync with it; the conformance job checks
`samay --version` and `serverInfo.version` and fails if they drift.

Publishing is not configured. The gate never pushes to NuGet; packages are pipeline artifacts
only. Offline installation and self-contained publishing are covered in
[DEPLOYMENT.md](DEPLOYMENT.md).

## Limitations

- No release has been published or tagged; 0.1.0 is in development.
- Only `net11.0` is supported; there is no .NET 10 build or CI leg.
- F# code formatting is not automated (no `.editorconfig`, no Fantomas manifest). The format gate
  checks whitespace, line endings and final newlines only.
- Test TRX files are artifacts, not a GitLab JUnit test report; no coverage collection or coverage
  threshold is configured.
- The gate runs on Linux containers only and tests deterministic, offline paths; it does not run a
  real LLM or embedding server.
- Conformance covers the CLI and MCP protocol; it does not test the VS Code extension or HTTP API,
  which are retired in `legacy/product-d/`.
- The offline hash embedder mostly matches exact words. Automatic capture and secret redaction are
  planned in [PLAN.md](PLAN.md) but are not implemented.
- The repository history still contains an embedding API key that must be rotated before the
  repository becomes public. See [PLAN.md](PLAN.md) and [legacy/README.md](../legacy/README.md).
- Shell commands are not sandboxed once `--allow-shell` is enabled; file writes and shell are off
  by default.

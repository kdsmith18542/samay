# Changelog

All notable changes to Samay are recorded in this file. Versions use Semantic Versioning while 0.x
is pre-1.0.

0.1.0 is in development. It has not been tagged, published to NuGet or released; the section below
describes the modular branch in this repository.

## [0.1.0] - unreleased

### Added

- Modular .NET 11 (`net11.0`) implementation with the dependency rule Core <- adapters <- Agent <-
  product shells:
  - `Samay.Core` — domain model, ports, configuration, task engine, tool registry, agent loop and
    formatting
  - `Samay.Memory` — SQLite store (WAL), hybrid search, workflows, failures, audit log, schema
    migration and offline hash embedder
  - `Samay.Providers` — OpenAI-compatible, Anthropic, HTTP embeddings and mock clients
  - `Samay.Tools` — workspace-confined file tools, read-only git, opt-in shell and deterministic
    code scan
  - `Samay.Agent` — composition root, memory tools and project indexer with code chunks
  - `Samay.Mcp` — MCP server library over newline-delimited JSON-RPC 2.0 stdio
  - `Samay.Cli` — the `samay` dotnet tool
- MCP memory server with eleven tools: `failure_record`, `failure_search`, `failures_list`,
  `workflow_record`, `workflow_search`, `memory_store`, `memory_search`, `memory_recent`,
  `memory_get`, `memory_delete` and `project_context`. A workflow counts as verified only when
  evidence is recorded.
- `samay` CLI commands: `mcp`, `ask`, `memory`, `index`, `workflows`, `failures`, `doctor`, `init`
  and `version`. `--mock` runs the agent offline with a deterministic provider.
- xUnit test projects for Core, Memory and MCP: `tests/Samay.Core.Tests`,
  `tests/Samay.Memory.Tests` and `tests/Samay.Mcp.Tests`.
- Documentation: [README](README.md), [architecture](docs/ARCHITECTURE.md),
  [offline deployment](docs/DEPLOYMENT.md), [plan](docs/PLAN.md) and
  [development](docs/development.md).
- Repository hygiene and CI foundation: [`.gitattributes`](.gitattributes),
  [security policy](SECURITY.md), this changelog, and a GitLab CI gate in
  [`.gitlab/ci/gate.yml`](.gitlab/ci/gate.yml) covering repository hygiene, whitespace checks,
  build and test, package verification, and installed-tool conformance.

### Changed

- Repository narrowed to Samay Memory (MCP server) and Samay Toolkit (.NET libraries), as decided
  in [docs/PLAN.md](docs/PLAN.md).
- Target framework moved to `net11.0`. `Directory.Build.props` sets version `0.1.0` and the MIT
  license expression.

- `samay index` stores the full text of longer code, Markdown, HTML, SQL and shell files in chunks. Before, only
  the first 1,500 characters of a Markdown file, and about the first 1,000 lines of a code file, could be found.
- Indexing again removes entries for deleted, renamed and shortened files, and saves all changes together.
- `samay index` warns when `--max-files` leaves files out.
- `IMemoryStore` has two new members, `ListByKindAsync` and `ApplyAsync`.
- `.gitlab-ci.yml` runs the gate in `.gitlab/ci/gate.yml` instead of the previous three jobs.

### Removed

- The HTTP API (`Samay.Api`, `Samay.Api.Tests`) and the VS Code extension were retired and moved
  to `legacy/product-d/`. They are not in `Samay.sln`, built or shipped.

### Security

- File tools are confined to the workspace after resolving symlinks; writes and shell commands are
  off by default.
- `SAMAY_OFFLINE=true` rejects non-loopback provider and embedding URLs. No telemetry is sent.

### Limitations

- No package or binary has been published yet; the libraries and `Samay.Cli` are built from source
  or local packages.
- Only .NET 11 is targeted. There is no .NET 10 build.
- The built-in hash embedder mostly matches exact words; configure `SAMAY_EMBEDDINGS_URL` for
  semantic recall.
- Capturing failed commands automatically and redacting secrets before storage are planned but not
  implemented (see [docs/PLAN.md](docs/PLAN.md)).
- A previously committed embedding API key remains in git history and must be rotated before the
  repository is made public.

# Samay

**One kernel, three products.** Samay is a local-first, modular AI development platform built in F#/.NET.
The same core modules power an MCP memory server, an embeddable .NET agent toolkit, and a hardened
local API for air-gapped/enterprise use.

| Product | What it is | Project(s) |
|---|---|---|
| **A — Samay Memory** | MCP server exposing persistent project memory + workflow learning to Claude Code, OpenCode, Cline, or any MCP client | `Samay.Mcp` (library) + `samay mcp` |
| **B — Samay Toolkit** | Embeddable .NET library: agent loop, memory store, LLM/embedding providers, policy-gated tools | `Samay.Core`, `Samay.Memory`, `Samay.Providers`, `Samay.Tools`, `Samay.Agent` |
| **D — Samay Enterprise** | Local-first HTTP API with API-key auth, audit log, workspace confinement and offline enforcement | `Samay.Api` + `samay serve` / `samay ask` / `samay doctor` |

---

## Architecture

```
                 ┌──────────────────────────────────────────────┐
                 │              Samay.Core  (product B)         │
                 │  domain · ports · config · agent loop ·      │
                 │  task engine · tool registry · formatting    │
                 └───────────────────────┬──────────────────────┘
                                         │ ports (ILLMClient, IMemoryStore,
        ┌──────────────────┬─────────────┼──────────────┬──────────────────┐
        ▼                  ▼             ▼              ▼                  ▼
  Samay.Memory       Samay.Providers  Samay.Tools   (adapters implement the Core ports)
  SQLite, hybrid     OpenAI-compatible,  fs_read/write,
  retrieval, audit   Anthropic, HTTP     fs_list/search, git,
  workflows          embeddings, mock    shell (policy-gated)
        └──────────────────┴─────────────┬──────────────┴──────────────────┘
                                         ▼
                                 Samay.Agent  (product B)
                           composition root / toolkit facade
                         ┌───────────────┼────────────────┐
                         ▼               ▼                ▼
                  Samay.Mcp (A)    Samay.Api (D)     Samay.Cli (all)
                  JSON-RPC stdio   ASP.NET Core      `samay mcp | ask | memory |
                  memory tools     local API         workflows | failures | serve |
                                                      doctor | init`
```

Dependency rule: `Core` depends on nothing internal; adapters depend only on `Core`; `Samay.Agent`
composes adapters; products (`Mcp`, `Api`, `Cli`) are thin shells over `Samay.Agent`/`Samay.Memory`.

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for module contracts, data model, endpoints and MCP tools.

---

## Repository layout

```
Samay.sln
Directory.Build.props
src/
  Samay.Core/        domain model, ports, config, agent loop, task engine, tool registry   (NuGet: Samay.Core)
  Samay.Memory/      SQLite store, hybrid search, workflows, failures, audit, hash embedder (NuGet: Samay.Memory)
  Samay.Providers/   OpenAI-compatible / Anthropic / mock LLM clients, HTTP embeddings     (NuGet: Samay.Providers)
  Samay.Tools/       workspace-confined file tools, read-only git, opt-in shell, static scan (NuGet: Samay.Tools)
  Samay.Agent/       composition root, memory tools, project indexer & code chunking       (NuGet: Samay.Agent)
  Samay.Mcp/         MCP server core (JSON-RPC 2.0 over stdio)                              (NuGet: Samay.Mcp)
  Samay.Api/         local-first HTTP API                                                   (NuGet: Samay.Api)
  Samay.Cli/         `samay` CLI (dotnet tool)                                              (NuGet: Samay.Cli)
tests/
  Samay.Core.Tests/  agent loop, task engine, config, tools, providers, code scan, project indexer
  Samay.Memory.Tests/ store, hybrid ranking, workflows, failures, audit
  Samay.Mcp.Tests/   MCP protocol session (initialize, tools/list, tools/call, errors)
  Samay.Api.Tests/   live Kestrel tests: auth, audit, workspace confinement, endpoints
samay-vscode-extension/   VS Code extension, migrated to the new API (ask, code tasks, scan, index, stats)
legacy/                   pre-modular snapshot for reference only (not built)
docs/                     architecture and guides
```

---

## Quick start

Prerequisites: **.NET 11 SDK** (no Docker, no GPU, no external services required).

```bash
dotnet build Samay.sln
dotnet test  Samay.sln

# Run the CLI straight from source
dotnet run --project src/Samay.Cli -- doctor
```

### Optional: install the CLI as a global tool

```bash
dotnet pack src/Samay.Cli -c Release -o ./artifacts/packages
dotnet tool install --global --add-source ./artifacts/packages Samay.Cli
samay --version
```

---

## Product A — MCP memory server

Any MCP-capable agent can share the Samay Brain (SQLite-backed project memory, verified workflows,
failed attempts) through ten tools: `memory_store`, `memory_search`, `memory_recent`, `memory_get`,
`memory_delete`, `workflow_record`, `workflow_search`, `failure_record`, `failures_list`,
`project_context`.

**Run over stdio:**

```bash
samay mcp --db ~/.samay/samay.db
```

**MCP client configuration** (Claude Code / OpenCode / Cline style):

```json
{
  "mcpServers": {
    "samay": {
      "command": "samay",
      "args": ["mcp", "--db", "/home/you/.samay/samay.db"]
    }
  }
}
```

Or without installing the tool:

```json
{
  "mcpServers": {
    "samay": {
      "command": "dotnet",
      "args": ["/path/to/samay/src/Samay.Cli/bin/Release/net11.0/samay.dll", "mcp", "--db", "/home/you/.samay/samay.db"]
    }
  }
}
```

stdout carries only protocol messages; diagnostics go to stderr. No API keys or network access are
needed — the default embedder is a deterministic offline feature-hash embedder.

Try it from the shell:

```bash
printf '%s\n' \
  '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"cli","version":"1"}}}' \
  '{"jsonrpc":"2.0","method":"notifications/initialized"}' \
  '{"jsonrpc":"2.0","id":2,"method":"tools/list"}' \
  | samay mcp --db /tmp/samay-demo.db
```

---

## Product B — .NET toolkit

Reference the packages (or project references) and wire an agent in a few lines:

```fsharp
open Samay.Core
open Samay.Agent

let config = Config.load None            // defaults + ~/.samay/config.json + SAMAY_* env vars
let agent = SamayAgent.create config     // SQLite store + provider + policy-gated tools

let result =
    agent.AskAsync("my-project", "Explain how the build is set up", workingDirectory = "/path/to/repo")
    |> fun t -> t.Result

printfn "%s" result.Answer
```

Core contracts live in `Samay.Core` (`ILLMClient`, `IEmbeddingClient`, `IMemoryStore`, `ILearningStore`,
`IAuditLog`, `ITool`) so you can swap any adapter. `Samay.Agent.createWith` accepts explicit
instances for tests or custom wiring; `MockLlmClient` is built in.

---

## Product D — local-first / air-gapped API

```bash
# Offline smoke run with the mock provider; API keys turn authentication on automatically
samay serve --urls http://127.0.0.1:5000 --api-key "$(openssl rand -hex 24)" --mock

# Entity-style default: config file / env driven
export SAMAY_API_KEYS="$(openssl rand -hex 24)"
export SAMAY_OFFLINE=true
export SAMAY_PROVIDER_KIND=openai-compatible
export SAMAY_BASE_URL=http://localhost:8080/v1
export SAMAY_MODEL=local-coder
samay serve --bind 127.0.0.1 --port 5000
```

Security model:

- **Auth**: `X-API-Key` or `Authorization: Bearer`; enforced when `RequireAuth=true`, when API keys are configured, or whenever the bind address is not loopback. A non-loopback bind with no keys refuses to start.
- **Audit**: every authenticated request (and every rejected one) is appended to SQLite with a key fingerprint (never the raw key) and outcome.
- **Workspace confinement**: `/api/agent/ask` only accepts `workingDirectory` inside `Server.AllowedRoots` (defaults to the server working directory).
- **Least privilege tools**: write access (`AllowWrite`) and shell (`AllowShell`) are opt-in; shell is off by default.
- **Offline enforcement**: `Offline=true` forbids non-loopback provider/embedding URLs at startup.
- **No telemetry**, no external calls unless you configure a remote provider.

Endpoints:

| Method | Path | Purpose |
|---|---|---|
| GET | `/health` | status, version, provider, offline flag, auth requirement (open) |
| POST | `/api/agent/ask` | run the agent (`prompt`, optional `projectId`, `workingDirectory`, `maxSteps`, `useMemory`) |
| POST | `/api/memory` | store a memory |
| POST | `/api/memory/search` | hybrid search |
| GET | `/api/memory/recent` | recent memories (`projectId`, `limit`) |
| DELETE | `/api/memory/{id}` | delete a memory |
| POST | `/api/workflows` | record a workflow |
| POST | `/api/workflows/search` | search workflows |
| POST | `/api/failures` / GET `/api/failures` | record/list failures |
| POST | `/api/context` | combined memory + workflow context bundle |
| POST | `/api/code/{explain,refactor,review,generate,docstring}` | code-assist tasks via the agent (text in → text out, no file writes) |
| POST | `/api/code/scan` | deterministic static scan for TODO/FIXME/eval/console.log/debugger (`filePath`) |
| POST | `/api/code/index` | index a project into memory (`projectPath`, `projectId`, `maxFiles`) + chunk large files |
| GET | `/api/stats` | counts: memories, workflows, failures, project-index entries, code chunks |
| GET | `/api/audit` | audit trail (`limit`) |

Example:

```bash
curl -s http://127.0.0.1:5000/health
curl -s -X POST http://127.0.0.1:5000/api/memory \
  -H "X-API-Key: $SAMAY_API_KEY" -H "Content-Type: application/json" \
  -d '{"projectId":"demo","title":"DB choice","content":"SQLite with WAL mode"}'
curl -s -X POST http://127.0.0.1:5000/api/agent/ask \
  -H "X-API-Key: $SAMAY_API_KEY" -H "Content-Type: application/json" \
  -d '{"prompt":"What database do we use?","projectId":"demo"}'
```

CLI reference: `samay --help`. Other commands: `samay memory add|search|recent|get|delete`,
`samay index [--project dir] [--project-id id] [--max-files n]`, `samay workflows search|record`,
`samay failures list|record`, `samay doctor`, `samay init`,
`samay ask "<prompt>" [--project dir] [--mock] [--max-steps n]`.

### VS Code extension

The extension (`samay-vscode-extension/`) now targets the modular API. Build it with:

```bash
cd samay-vscode-extension
npm ci
npm run compile        # or `npx tsc -p ./ --noEmit` to type-check
```

Settings: `samay.backendUrl` (default `http://localhost:5000`) and `samay.apiKey` (sent as `X-API-Key`;
leave empty if your server runs on loopback without keys). Chat uses `/api/agent/ask`; Explain/Refactor/
Review/Generate/Docstring use `/api/code/*`; scan-on-save uses `/api/code/scan`; Index Project uses
`/api/code/index`; Brain stats use `/api/stats`. The legacy SignalR hub and issue-tracking endpoints
were removed server-side, so the extension polls `/health` for connectivity and the Issues panel stays
empty until issue workflows land (see roadmap).

---

## Configuration

Precedence: defaults → config JSON (`--config`, `$SAMAY_CONFIG`, or `~/.samay/config.json`) → environment variables.

| Setting | Env | Default |
|---|---|---|
| Data dir | `SAMAY_DATA_DIR` | `~/.samay` |
| SQLite DB | `SAMAY_DB_PATH` | `<data dir>/samay.db` |
| Offline mode | `SAMAY_OFFLINE` | `false` |
| Provider kind | `SAMAY_PROVIDER_KIND` | `openai-compatible` (`anthropic`, `mock`) |
| Provider base URL | `SAMAY_BASE_URL` | `http://localhost:8080/v1` |
| Model | `SAMAY_MODEL` | `local-model` |
| API key | `SAMAY_API_KEY` | unset |
| Embeddings URL | `SAMAY_EMBEDDINGS_URL` | unset → built-in offline hash embedder |
| Embeddings model/key/dims | `SAMAY_EMBEDDINGS_MODEL`, `_API_KEY`, `_DIMENSIONS` | `text-embedding-3-small`, unset, `384` |
| Agent max steps | `SAMAY_MAX_STEPS` | `8` |
| Server bind/port | `SAMAY_BIND`, `SAMAY_PORT` | `127.0.0.1`, `5000` |
| Auth required | `SAMAY_REQUIRE_AUTH` | `false` |
| API keys | `SAMAY_API_KEYS` (comma-separated) | `[]` |
| Allowed roots | `SAMAY_ALLOWED_ROOTS` (comma-separated) | `[]` → server cwd |
| Allow write / shell | `SAMAY_ALLOW_WRITE`, `SAMAY_ALLOW_SHELL` | `true`, `false` |

Any OpenAI-compatible local server works as the provider (llama.cpp server, Ollama, vLLM, LM Studio):
point `SAMAY_BASE_URL` at `http://localhost:8080/v1` (or Ollama's `http://localhost:11434/v1`) and set
`SAMAY_MODEL`. Use a model with a 16k+ context and tool-calling competence for agentic work.
For HTTP embeddings set `SAMAY_EMBEDDINGS_URL=http://localhost:8080/v1` (the store adds `/embeddings`),
or keep the zero-dependency offline embedder.

The agent's tool protocol is plain JSON (`{"tool":"fs_read","arguments":{"path":"README.md"}}`), so it
works even with small local models that lack native function calling.

---

## Current status and roadmap

Working today (covered by 60 automated tests on **.NET 11**):

- Core agent loop with memory retrieval, tool calls, step limits, audit hooks and offline/mock providers
- SQLite Brain: memories, hybrid vector+lexical search, workflows, failures, audit log, WAL mode
- MCP server (A) with 10 tools over stdio; verified by a full protocol session test
- Local API (D) with auth, audit, allowed roots, offline enforcement, memory/workflow/failure/agent endpoints
- Code assist endpoints + deterministic static scanner + project indexing/code chunking (idempotent, deterministic ids)
- CLI: `mcp`, `ask`, `index`, `memory`, `workflows`, `failures`, `serve`, `doctor`, `init`
- Sandboxed file tools, read-only git tool, opt-in shell tool, task engine
- VS Code extension migrated to the modular API (health, chat, code tasks, scan, index, stats)

Roadmap (updated):

1. ~~Migrate the VS Code extension to the new API~~ — done (legacy SignalR hub replaced by health polling;
   issue/task panels await the issue-workflow module).
2. Port the remaining valuable legacy modules: ~~project indexing & code chunking~~ (done),
   ~~static scan~~ (done); remaining: rule engine, issue/plan workflows, git diff/apply, optional ChromaDB adapter.
3. MCP client support in `Samay.Mcp` (consume external MCP servers as agent tools) and optional HTTP/SSE transport.
4. `dotnet pack` signing/publishing of the B packages to a NuGet feed; multi-target `net8.0;net11.0` if needed.
5. Air-gapped deployment recipes — see [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) (offline NuGet folder,
   local model server, systemd units, security checklist).

## License

MIT — see [LICENSE](LICENSE). The pre-modular code under `legacy/` is kept for reference and was
originally marked private; remove it if you do not want it covered by the MIT license.

# Samay

A local memory for coding agents that remembers **what failed** and **what was proven to work**.

Samay runs as an MCP server for Claude Code, OpenCode, Cline or any other MCP client. Everything is
stored in one SQLite file on your machine.

| Part | What it is | Project(s) |
|---|---|---|
| **Samay Memory** | The product: an MCP server for failed attempts, proven workflows and project memory | `Samay.Mcp` + `samay mcp` |
| **Samay Toolkit** | The .NET libraries it is built on: memory store, providers, policy-gated tools, agent loop | `Samay.Core`, `Samay.Memory`, `Samay.Providers`, `Samay.Tools`, `Samay.Agent` |

See [docs/PLAN.md](docs/PLAN.md) for direction and milestones.

---

## Architecture

```
Samay.Core                          domain, ports, config, agent loop
   ├── Samay.Memory                 SQLite store, search, failures, workflows
   ├── Samay.Providers              OpenAI-compatible, Anthropic, embeddings, mock
   └── Samay.Tools                  workspace-confined files, git, shell
          └── Samay.Agent           wires the above together
Samay.Mcp  (uses Core)              MCP server
Samay.Cli  (uses Agent and Mcp)     the `samay` command
```

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for module contracts, data model and MCP tools.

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
  Samay.Cli/         `samay` CLI (dotnet tool)                                              (NuGet: Samay.Cli)
tests/
  Samay.Core.Tests/  agent loop, task engine, config, tools, providers, code scan, project indexer
  Samay.Memory.Tests/ store, hybrid ranking, workflows, failures, audit
  Samay.Mcp.Tests/   MCP protocol session (initialize, tools/list, tools/call, errors)
legacy/                   retired code for reference only (not built)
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

## MCP memory server

Any MCP client gets eleven tools:

| Tools | Use |
|---|---|
| `failure_record`, `failure_search`, `failures_list` | Remember what did not work, and check before trying a fix |
| `workflow_record`, `workflow_search` | Remember what worked. A workflow is only marked verified when `evidence` is given (test run, commit, output) |
| `memory_store`, `memory_search`, `memory_recent`, `memory_get`, `memory_delete` | General project notes and decisions |
| `project_context` | Failed attempts, memories and workflows for a task, in one call |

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

## .NET toolkit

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

## CLI

`samay mcp`, `samay ask "<prompt>"`, `samay memory add|search|recent|get|delete`, `samay failures search|list|record`,
`samay workflows search|record`, `samay index`, `samay doctor`, `samay init`. Run `samay --help` for options.

### Search a folder from another program

`samay index` and `samay memory search --json` need no model server, and print JSON that other programs can read:

```bash
samay index --project ./docs --project-id docs --db ./docs.db --json
samay memory search "how are keys rotated" --project-id docs --db ./docs.db --limit 5 --json
```

Each hit has `record.title` (`guide.md [lines 12-40]`), `record.content` (the exact text) and `score`. The exit code is 0
on success, including when nothing matches (`[]`), 2 for wrong usage and 1 for other errors, which go to stderr.

Indexing again updates the index to match the folder: changed files are replaced and deleted files are removed.
Use one project id per folder, because indexing a second folder under the same id replaces the first one's index.
Notes, workflows and failures are not affected. At most 500 files are indexed unless `--max-files` is given, and files
over 256 KB are skipped.

## Safety

- File tools are confined to the workspace, including through symlinks.
- File writes and shell commands are off by default (`--allow-write`, `--allow-shell`). Shell commands are not
  sandboxed once enabled.
- `SAMAY_OFFLINE=true` rejects provider and embedding URLs that are not on this machine.
- No telemetry, and no network calls unless you configure a remote provider.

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
| Allow write / shell | `SAMAY_ALLOW_WRITE`, `SAMAY_ALLOW_SHELL` | `false`, `false` |

Any OpenAI-compatible local server works as the provider (llama.cpp server, Ollama, vLLM, LM Studio):
point `SAMAY_BASE_URL` at `http://localhost:8080/v1` (or Ollama's `http://localhost:11434/v1`) and set
`SAMAY_MODEL`. Use a model with a 16k+ context and tool-calling competence for agentic work.
For HTTP embeddings set `SAMAY_EMBEDDINGS_URL=http://localhost:8080/v1` (the store adds `/embeddings`),
or keep the zero-dependency offline embedder.

The agent's tool protocol is plain JSON (`{"tool":"fs_read","arguments":{"path":"README.md"}}`), so it
works even with small local models that lack native function calling.

---

## Status

Early (0.1.0). The default offline embedder mostly matches exact words, so configure `SAMAY_EMBEDDINGS_URL`
for better recall on reworded questions. Memories are saved when the agent calls a tool; automatic capture
is planned. See [docs/PLAN.md](docs/PLAN.md).

## License

MIT — see [LICENSE](LICENSE). The pre-modular code under `legacy/` is kept for reference and was
originally marked private; remove it if you do not want it covered by the MIT license.

# Samay Architecture

## Goal

Samay is built as a platform of composable modules instead of one monolithic application, so the same
kernel can be shipped as three different products:

- **A. Samay Memory** — an MCP server that gives any coding agent durable project memory and workflow learning.
- **B. Samay Toolkit** — NuGet-packable .NET libraries for embedding the Samay agent loop in other applications.
- **D. Samay Enterprise** — a local-first, air-gap-friendly HTTP API (plus CLI) with auth, audit and workspace confinement.

## Dependency rule

```
Samay.Core  (no internal dependencies)
   ▲    ▲    ▲    ▲
   │    │    │    │
Memory Providers Tools   (adapters; only depend on Core)
   ▲    ▲    ▲
   └────┴────┴────► Samay.Agent  (composition root, product B facade)
                         ▲
             ┌───────────┼────────────┐
          Samay.Mcp    Samay.Api   Samay.Cli
          (product A)  (product D) (thin entrypoint for A/B/D)
```

Nothing in `Samay.Core` references SQLite, HTTP, ASP.NET Core or the filesystem. Adapters implement
interfaces declared in `Samay.Core/Ports.fs`. Product shells (`Mcp`, `Api`, `Cli`) contain transport
and argument parsing only.

## Modules

### Samay.Core
- `Domain.fs` — records for chat, tools, memory, workflows, failures, audit events, agent requests/results and steps.
- `Ports.fs` — `ILLMClient`, `IEmbeddingClient`, `IMemoryStore`, `ILearningStore`, `IAuditLog`, `ITool`, `ToolContext`.
- `Config.fs` — `SamayConfig` (data dir, DB path, offline flag, provider, embeddings, agent, server), JSON merge-over-defaults loading, `SAMAY_*` env overrides, loopback URL detection.
- `TaskEngine.fs` — dependency-aware task engine with priorities, retries and timeouts (carried over from the legacy Brain with a corrected scheduler).
- `ToolRegistry.fs` — immutable tool lookup/invocation; unknown tools and exceptions become error results.
- `AgentLoop.fs` — provider-agnostic loop: memory retrieval → system prompt → LLM completion → JSON tool call → tool result → repeat until final text or `MaxSteps`. Emits `AgentStep` events and writes audit entries.
- `Formatting.fs` — shared human/LLM-readable formatting for memory hits, workflows, failures and context bundles.

### Samay.Memory
- `SqliteMemoryStore` implements `IMemoryStore`, `ILearningStore` and `IAuditLog` on one SQLite file (WAL mode).
- Hybrid search: score = `0.6·cosine(embedding) + 0.4·lexical coverage + 0.05·importance` when a vector exists, else `0.7·lexical + 0.05·importance`. Filters by `projectId` and `kind`.
- Workflow search uses `0.5·Jaccard + 0.5·query-coverage` over title, description, plan and tags.
- `HashEmbedder` — deterministic FNV-1a feature-hashing embedder (256 dims, unigrams + bigrams, L2-normalized). Zero dependencies, fully offline. Swap in `HttpEmbeddingClient` via `SAMAY_EMBEDDINGS_URL` for real embeddings.

Schema:
- `memories(Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt, Embedding BLOB)`
- `workflows(Id, ProjectId, Title, Description, Plan, Result, Tags, Verified, CreatedAt)`
- `failures(Id, ProjectId, Title, Description, Error, Attempt, CreatedAt)`
- `audit_events(Id, Timestamp, Actor, Action, Resource, Outcome, Detail)`
- `schema_meta(Key, Value)`

### Samay.Providers
- `OpenAiCompatibleClient` — `/chat/completions`; works with llama.cpp server, Ollama, vLLM, LM Studio and OpenAI. Handles string and array-of-parts content.
- `AnthropicClient` — `/messages`; hoists system messages to the top-level `system` field and concatenates text blocks.
- `HttpEmbeddingClient` — `/embeddings`; reorders results by `index` and learns vector dimensions from responses.
- `MockLlmClient` — deterministic final/scripted/responder-driven client for tests and offline smoke runs.

### Samay.Tools
- `Policy.resolvePath` / `resolveWithinRoots` — workspace and allowed-root confinement for every model-supplied path.
- `fs_read`, `fs_write` (requires `AllowWrite`), `fs_list`, `fs_search` — text file tools with size/output caps and skipped build/VCS directories.
- `git` — read-only subset: `status`, `diff`, `log`, `branch`, `show`. Argument-list process invocation, no shell.
- `shell` — requires `AllowShell`; `/bin/sh -c` (or `cmd /C`) with timeout, process-tree kill and output caps.
- `CodeScan` — deterministic static scan of a workspace file (TODO/FIXME, debugger, eval, console.log, dangerouslySetInnerHTML, printStackTrace) returning typed findings with line/column/severity.
- `DefaultTools.forPolicy allowWrite allowShell` filters the tool registry by policy.

### Samay.Agent
- `SamayAgent` type + factory module: `SamayAgent.create config` builds the embedder, SQLite store, provider and tool registry from configuration, then exposes `AskAsync`, `RunAsync`, `BuildContextAsync`.
- `SamayAgent.createWith` accepts explicit ports for tests/custom composition; `SamayAgent.createStore` is shared by MCP/CLI.
- `MemoryTools` exposes `memory_store`, `memory_search`, `workflow_search` to the agent, scoped to `ToolContext.ProjectId`.
- `ProjectIndexer.indexProjectAsync` walks a workspace (skipping VCS/build/dependency dirs), extracts symbols with per-language regexes, stores one `project-index` memory per text file with deterministic SHA-256-derived ids (re-indexing is idempotent), and stores `code-chunk` memories (120-line windows, 100-line step, max 10 per file) for large code files.
- Offline enforcement lives here: `Offline=true` rejects non-loopback provider/embedding base URLs and the Anthropic provider.

### Samay.Mcp (product A)
- `McpServer` speaks JSON-RPC 2.0 over newline-delimited stdio: `initialize`, `ping`, `tools/list`, `tools/call`, `resources/list`, `prompts/list`, `shutdown`. Notifications are ignored without a response; malformed JSON returns `-32700`, unknown methods `-32601`, unknown tools `-32602`.
- `McpTools.create memory learning` builds the ten memory/workflow/failure tools with JSON-Schema parameter descriptions.
- Transport is abstracted over `TextReader`/`TextWriter` so the protocol is unit-testable without spawning a process.

### Samay.Api (product D)
- Minimal-API ASP.NET Core application built by `Server.createApp config agent urls` (library, no hidden host).
- Middleware order: auth check (401 + audit) → endpoint → audit outcome. `/health` is open and not audited.
- `Auth.isAuthRequired` = `RequireAuth` OR non-loopback bind OR any configured API key. API keys are compared with fixed-time equality; audit actors are SHA-256 key fingerprints.
- `/api/agent/ask` confines `workingDirectory` to `Server.AllowedRoots` and derives the default project id from the workspace directory name.
- Code assist endpoints (`/api/code/explain`, `refactor`, `review`, `generate`, `docstring`) wrap the agent with task-specific prompts and never write files or run shell (`AllowWrite=false`, `AllowShell=false`); `refactor`/`generate` extract the first fenced code block from the reply. `/api/code/scan` uses `CodeScan`, `/api/code/index` uses `ProjectIndexer` on an allowed root, `/api/stats` reports store counts.
- Request DTOs are separate `[<CLIMutable>]` records (`Models.fs`); JSON uses `JsonFSharpConverter` with `WithSkippableOptionFields()` so omitted optional request fields deserialize to `None`.

### VS Code extension
`samay-vscode-extension/` was migrated from the legacy `/api/agent/*` + SignalR contract: `backendService.ts` speaks to the new REST API with `X-API-Key`, maps chat to `/api/agent/ask`, code actions to `/api/code/*`, scan/index to `/api/code/scan|index`, and stats to `/api/stats`; `webSocketService.ts` became a lightweight `/health` poller; issue-tracking and autonomous-mode UI helpers degrade gracefully until the issue-workflow module exists.

### Samay.Cli
- Single `samay` dotnet tool that hosts all surfaces: `mcp`, `ask`, `index`, `memory`, `workflows`, `failures`, `serve`, `doctor`, `init`.
- Hand-rolled flag parser (supports `--flag value` and `--flag=value`, repeatable `--api-key`).
- `--mock` switches the provider to the deterministic mock and forces offline mode, which makes end-to-end smoke tests possible without a model server.

## Extending

- **New LLM provider**: implement `ILLMClient` in a new project/file, add a case to `SamayAgent.createLlm`.
- **New tool**: implement `ITool` (schema + `ExecuteAsync`), add it to the registry (`ToolRegistry.WithTools`) or `DefaultTools.forPolicy`.
- **New store**: implement `IMemoryStore`/`ILearningStore`/`IAuditLog` (e.g. Postgres, ChromaDB, in-memory) and pass it to `SamayAgent.createWith`.
- **New MCP tool**: return another `McpTool` record from `McpTools.create`.
- **New API endpoint**: map it in `Server.createApp`; auth/audit middleware covers it automatically.

## Migration from legacy

The legacy monolith (`legacy/Samay.Brain`) had a single 21k-line F# assembly with circular-ish
coupling (e.g. `LLMProvider` performed persistence, `Commands.fs` reached into every module), a broken
API build and CI pipelines pointing at non-existent paths. The modular rewrite keeps the proven ideas
(JSON tool routing, memory + workflow learning, SQLite, offline-first) but re-derives the boundaries
around ports and adapters. See `legacy/README.md` for the file-to-module mapping; the remaining
high-value legacy modules (project indexing/code chunking, rule engine, issue workflows) are listed in
the root README roadmap.

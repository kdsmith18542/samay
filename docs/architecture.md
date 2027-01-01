# Samay Architecture

## Goal

Samay is a local MCP memory server for coding agents, focused on failed attempts and proven workflows.
It is built from small .NET libraries (the toolkit) that can also be embedded directly.
See [the plan](plan.md) for scope.

## Dependency rule

```
Samay.Core  (no internal dependencies)
   ▲        ▲         ▲        ▲
Memory   Providers   Tools    Mcp     (only depend on Core)
   ▲        ▲         ▲        ▲
   └────────┴────┬────┘        │
            Samay.Agent        │
                 ▲             │
                 └──Samay.Cli──┘
```

Nothing in `Samay.Core` references SQLite or HTTP. Adapters implement
interfaces declared in `Samay.Core/Ports.fs`. Product shells (`Mcp`, `Cli`) contain transport
and argument parsing only.

## Modules

### Samay.Core
- `Domain.fs` — records for chat, tools, memory, workflows, failures, audit events, agent requests/results and steps.
- `Ports.fs` — `ILLMClient`, `IEmbeddingClient`, `IMemoryStore`, `ILearningStore`, `IAuditLog`, `ITool`, `ToolContext`.
- `Config.fs` — `SamayConfig` (data dir, DB path, offline flag, provider, embeddings, agent, tool permissions), JSON merge-over-defaults loading, `SAMAY_*` env overrides, loopback URL detection.
- `TaskEngine.fs` — dependency-aware task engine with priorities, retries and timeouts (carried over from the legacy Brain with a corrected scheduler).
- `ToolRegistry.fs` — immutable tool lookup/invocation; unknown tools and exceptions become error results.
- `AgentLoop.fs` — provider-agnostic loop: memory retrieval → system prompt → LLM completion → JSON tool call → tool result → repeat until final text or `MaxSteps`. Emits `AgentStep` events and writes audit entries.
- `Formatting.fs` — shared human/LLM-readable formatting for memory hits, workflows, failures and context bundles.

### Samay.Memory
- `SqliteMemoryStore` implements `IMemoryStore`, `ILearningStore` and `IAuditLog` on one SQLite file (WAL mode).
- Hybrid search: score = `0.6·cosine(embedding) + 0.4·lexical coverage + 0.05·importance` when a vector exists, else `0.7·lexical + 0.05·importance`. Filters by `projectId` and `kind`.
- Workflow and failure search use `0.5·Jaccard + 0.5·query-coverage`. Filler words are dropped from queries.
- `Verified` is only kept when `Evidence` is non-empty. Databases from before the `Evidence` column are migrated on open, and their workflows read as unverified.
- `HashEmbedder` — deterministic FNV-1a feature-hashing embedder (256 dims, unigrams + bigrams, L2-normalized). Zero dependencies, fully offline. Swap in `HttpEmbeddingClient` via `SAMAY_EMBEDDINGS_URL` for real embeddings.

Schema:
- `memories(Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt, Embedding BLOB)`
- `workflows(Id, ProjectId, Title, Description, Plan, Result, Tags, Verified, Evidence, CreatedAt)`
- `failures(Id, ProjectId, Title, Description, Error, Attempt, CreatedAt)`
- `audit_events(Id, Timestamp, Actor, Action, Resource, Outcome, Detail)`
- `schema_meta(Key, Value)`

### Samay.Providers
- `OpenAiCompatibleClient` — `/chat/completions`; works with llama.cpp server, Ollama, vLLM, LM Studio and OpenAI. Handles string and array-of-parts content.
- `AnthropicClient` — `/messages`; hoists system messages to the top-level `system` field and concatenates text blocks.
- `HttpEmbeddingClient` — `/embeddings`; reorders results by `index` and learns vector dimensions from responses.
- `MockLlmClient` — deterministic final/scripted/responder-driven client for tests and offline smoke runs.

### Samay.Tools
- `Policy.resolvePath` / `resolveWithinRoots` — workspace and allowed-root confinement for every model-supplied path, checked after following symlinks.
- `fs_read`, `fs_write` (requires `AllowWrite`), `fs_list`, `fs_search` — text file tools with size/output caps and skipped build/VCS directories.
- `git` — read-only subset: `status`, `diff`, `log`, `branch`, `show`. Argument-list process invocation, no shell.
- `shell` — requires `AllowShell`; `/bin/sh -c` (or `cmd /C`) with timeout, process-tree kill and output caps.
- `CodeScan` — deterministic static scan of a workspace file (TODO/FIXME, debugger, eval, console.log, dangerouslySetInnerHTML, printStackTrace) returning typed findings with line/column/severity.
- `DefaultTools.forPolicy allowWrite allowShell` filters the tool registry by policy.

### Samay.Agent
- `SamayAgent` type + factory module: `SamayAgent.create config` builds the embedder, SQLite store, provider and tool registry from configuration, then exposes `AskAsync`, `RunAsync`, `BuildContextAsync`.
- `SamayAgent.createWith` accepts explicit ports for tests/custom composition; `SamayAgent.createStore` is shared by the MCP server and CLI.
- `MemoryTools` exposes `memory_store`, `memory_search`, `workflow_search`, `failure_search` to the agent, scoped to `ToolContext.ProjectId`.
- `ProjectIndexer.indexProjectAsync` walks a workspace (skipping VCS/build/dependency dirs), extracts symbols with per-language regexes and stores one `project-index` memory per text file, holding its first 1,500 characters. Longer code, Markdown, HTML, SQL and shell files are also stored in full as chunks: `code-chunk` (up to 120 lines or 4,000 characters, with some overlap) and `doc-chunk` (up to 2,000 characters, split at Markdown headings where possible). JSON, YAML, TOML and CSS files are not chunked, so lock files do not fill the index.
- Re-indexing makes the index match the directory. Ids are SHA-256-derived, so changed entries are replaced, and entries whose file or section is gone are deleted, including files now left out by the file limit. Entries of files that could not be read are kept. Everything is saved in one transaction through `IMemoryStore.ApplyAsync`. A project id stands for one directory.
- Offline enforcement lives here: `Offline=true` rejects non-loopback provider/embedding base URLs and the Anthropic provider.

### Samay.Mcp
- `McpServer` speaks JSON-RPC 2.0 over newline-delimited stdio: `initialize`, `ping`, `tools/list`, `tools/call`, `resources/list`, `prompts/list`, `shutdown`. Notifications are ignored without a response; malformed JSON returns `-32700`, unknown methods `-32601`, unknown tools `-32602`.
- `McpTools.create memory learning` builds the eleven memory/workflow/failure tools with JSON-Schema parameter descriptions.
- Transport is abstracted over `TextReader`/`TextWriter` so the protocol is unit-testable without spawning a process.

### Samay.Cli
- Single `samay` dotnet tool that hosts all surfaces: `mcp`, `ask`, `index`, `memory`, `workflows`, `failures`, `doctor`, `init`.
- Hand-rolled flag parser (supports `--flag value` and `--flag=value`).
- `--mock` switches the provider to the deterministic mock and forces offline mode, which makes end-to-end smoke tests possible without a model server.

## Extending

- **New LLM provider**: implement `ILLMClient` in a new project/file, add a case to `SamayAgent.createLlm`.
- **New tool**: implement `ITool` (schema + `ExecuteAsync`), add it to the registry (`ToolRegistry.WithTools`) or `DefaultTools.forPolicy`.
- **New store**: implement `IMemoryStore`/`ILearningStore`/`IAuditLog` (e.g. Postgres, ChromaDB, in-memory) and pass it to `SamayAgent.createWith`.
- **New MCP tool**: return another `McpTool` record from `McpTools.create`.

## Migration from legacy

The legacy monolith (`legacy/Samay.Brain`) had a single 21k-line F# assembly with circular-ish
coupling (e.g. `LLMProvider` performed persistence, `Commands.fs` reached into every module), a broken
API build and CI pipelines pointing at non-existent paths. The modular rewrite keeps the proven ideas
(JSON tool routing, memory + workflow learning, SQLite, offline-first) but re-derives the boundaries
around ports and adapters. See `legacy/README.md` for the file-to-module mapping; the HTTP API
and VS Code extension were retired later and are in `legacy/product-d/`.

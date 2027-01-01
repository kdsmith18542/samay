# Legacy code

This directory preserves the original monolithic codebase for reference while the
modular platform in `src/` is built out. Nothing here is part of `Samay.sln` and
nothing here is built, tested or shipped.

`product-d/` holds the HTTP API, its tests and the VS Code extension, retired on 25 December 2026 when Samay
was narrowed to the memory server. They worked at commit `f55143e`; the core has changed since.

The rest is the original monolith:

- `Samay.Brain/` — original F# monolith (types, SQLite database, ChromaDB vector index,
  LLM provider, commands, security, learning, task engine, MCP client, etc.).
- `Samay.API/` — original ASP.NET Core API (does **not** compile at HEAD; 38 build errors
  caused by missing types/handlers in `AgentController.fs`).
- `Samay.CLI/`, `Samay.Brain.Tests/`, `tests/` — original CLI and test projects.
- `embeddings/`, `llm/`, `vector-db/`, `scripts/` — original native service setup
  (llama.cpp + embeddings + ChromaDB) and helper scripts.
- `docs/` — original design blueprints and guides.
- `Samay.Legacy.sln` — original solution (project paths are relative to this folder's
  former location, so adjust paths if you ever build it).
- `SAMAY_SERVICES_README.md`, `TODO.md`, `config.json` — original service docs/TODO/config.

Useful migration reference points:

| Legacy file | New home |
|---|---|
| `Samay.Brain/TaskEngine.fs` | `src/Samay.Core/TaskEngine.fs` |
| `Samay.Brain/Types.fs` + `Config.fs` | `src/Samay.Core/Domain.fs`, `Ports.fs`, `Config.fs` |
| `Samay.Brain/Database.fs`, `MemoryRetrieval.fs`, `AdvancedLearning.fs` | `src/Samay.Memory/SqliteMemoryStore.fs` |
| `Samay.Brain/LLMProvider.fs`, `VectorIndex.fs` (embedding parts) | `src/Samay.Providers/` |
| `Samay.Brain/Security.fs`, `Tools/FileSystem.fs`, `Exec.fs`, `GitIntegration.fs` | `src/Samay.Tools/` |
| `Samay.Brain/McpClient.fs` | not planned |
| `Samay.Brain/Commands.fs`, `*Learning*.fs`, `RuleEngine.fs`, `ProjectIndexing.fs` | indexing ported to `Samay.Agent`; the rest is not planned |

A previously committed embedding API key was scrubbed from this tree. It still
exists in git history: rotate it and consider history rewriting before making the
repository public.

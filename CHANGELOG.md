# Changelog

## 0.1.0

Not published yet. Samay was rewritten as a local MCP memory server and a set of .NET libraries.

### New

- An MCP server with twelve tools for failed attempts, workflows and project notes. A workflow counts as verified only when evidence is recorded, and a failure can be linked to the workflow that solved it.
- The `samay` command: `mcp`, `ask`, `memory`, `index`, `workflows`, `failures`, `hook`, `doctor`, `init` and `version`. `--mock` runs the agent offline.
- `samay hook claude` records failed Claude Code shell commands automatically, and `samay hook install claude` adds it to Claude Code's settings.
- `samay index` stores the full text of code, Markdown, HTML, SQL and shell files. Indexing again removes deleted files, and saves all changes together.
- The built-in embedder is now a local neural model: 64-dimension static token embeddings from `potion-base-2M` (Model2Vec), stored in `Samay.Memory` and run offline on the CPU. The hash embedder stays available as a baseline.
- Failure and workflow search now combine the local embeddings with shared-word matching, so reworded error queries find earlier failed attempts.
- The agent loop injects matching failed attempts and working workflows into its context automatically.
- A recall benchmark for reworded questions runs in CI to compare embedders.
- Seven packages for .NET 10 and .NET 11: `Samay.Core`, `Samay.Memory`, `Samay.Providers`, `Samay.Tools`, `Samay.Agent`, `Samay.Mcp` and `Samay.Cli`.

### Security

- Common API keys, tokens, private keys, authorization headers and credential assignments are redacted before memories, workflows, failures and audit events are stored. Redaction is best-effort.
- File tools stay inside the workspace, including through symbolic links. File writes and shell commands are off by default.
- `SAMAY_OFFLINE=true` refuses model and embeddings addresses that aren't on this machine. No telemetry is sent.

### Removed

- The HTTP API and the VS Code extension. Their code is in the Git history, up to commit `cc31c95`.

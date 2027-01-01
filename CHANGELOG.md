# Changelog

## 0.1.0

Not published yet. Samay was rewritten as a local MCP memory server and a set of .NET libraries.

### New

- An MCP server with eleven tools for failed attempts, workflows and project notes. A workflow counts as verified only when evidence is recorded.
- The `samay` command: `mcp`, `ask`, `memory`, `index`, `workflows`, `failures`, `doctor`, `init` and `version`. `--mock` runs the agent offline.
- `samay index` stores the full text of code, Markdown, HTML, SQL and shell files. Indexing again removes deleted files, and saves all changes together.
- Seven packages for .NET 10 and .NET 11: `Samay.Core`, `Samay.Memory`, `Samay.Providers`, `Samay.Tools`, `Samay.Agent`, `Samay.Mcp` and `Samay.Cli`.

### Security

- File tools stay inside the workspace, including through symbolic links. File writes and shell commands are off by default.
- `SAMAY_OFFLINE=true` refuses model and embeddings addresses that aren't on this machine. No telemetry is sent.

### Removed

- The HTTP API and the VS Code extension. Their code is in the Git history, up to commit `cc31c95`.

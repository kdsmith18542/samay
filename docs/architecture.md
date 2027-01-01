# Architecture

`Samay.Core` knows nothing about SQLite or HTTP. `Samay.Memory`, `Samay.Providers`, `Samay.Tools` and `Samay.Mcp` depend only on it. `Samay.Agent` puts them together, and `Samay.Cli` runs the agent and the MCP server.

| Library | What it does |
| --- | --- |
| `Samay.Core` | the data types, the interfaces the other libraries implement (`Ports.fs`), settings, and the agent loop |
| `Samay.Memory` | stores everything in one SQLite file, searches it, and has the bundled offline neural embedder |
| `Samay.Providers` | clients for OpenAI-compatible servers, Anthropic and embeddings, and a mock for tests |
| `Samay.Tools` | file, read-only git and shell tools, and a code scan |
| `Samay.Agent` | builds an agent from the settings; memory tools, capture hooks, automatic recall and the folder indexer |
| `Samay.Mcp` | the MCP server: JSON-RPC 2.0, one UTF-8 message per line, over stdin and stdout |

## Data

The tables are `memories`, `workflows`, `failures` and `audit_events`. Older databases are upgraded when they are opened. A workflow is stored as verified only if it has evidence. A failure can store the id of the workflow that solved it. Project stats compare failure embeddings with all earlier failures in the same project to count repeats. The embedding of a failure from the capture hook covers its command and error output, not the hook's fixed wording.

## Search

- **Notes and documents** are scored by vector similarity and by how many of the query's words they contain.
- **Failures and workflows** are scored by shared words and by vector similarity, just like notes and documents.
- The built-in embedder is a small local neural model: static 64-dimension token embeddings distilled from `bge-base-en-v1.5` with Model2Vec. It runs on the CPU with no server or native library. An embeddings server replaces it, and the hash embedder remains available as a lexical baseline.
- **Automatic recall** (`Samay.Memory.Recall`) is stricter than search: a failure or workflow has to share a distinctive word with the prompt and be similar to it. It always uses the built-in embedder and only reads the database. The tests check it with sample prompts that should and shouldn't get a note.
- `Samay.Memory.RecallBenchmark` measures recall on reworded questions; the tests run it in CI for both the local neural and hash embedders.

## Indexing

Each file gets one entry with its first 1,500 characters. Longer code, Markdown, HTML, SQL and shell files are also stored in full, in chunks:

| Kind | Chunk size | Split at |
| --- | --- | --- |
| `code-chunk` | up to 120 lines or 4,000 characters, with some overlap | lines |
| `doc-chunk` | up to 2,000 characters | Markdown headings where possible |

A new run replaces changed entries and removes those of deleted files, in one transaction. Entries of files that couldn't be read are kept.

## Capture and safety

- `samay hook claude` reads one Claude Code hook event from stdin and records failed shell commands as failures. `samay hook install claude` adds the hook to Claude Code's settings.
- For a prompt event, the same command returns the notes that fit the prompt. The OpenCode plugin runs `samay recall` for that.
- Common secrets are redacted before memories, workflows, failures and audit events are stored.
- On Linux and macOS, `PrivateFiles` creates the database, backups and the settings file for the current user only, and takes away other users' access to existing ones.
- File tools resolve symbolic links first, and refuse paths outside the workspace.
- The git tool needs git 2.31 or later. It ignores the programs that a repository names in its own settings, such as filters, hooks, external diffs and file watchers, and doesn't look for changes inside submodules or download missing objects. Filters from the user's own git settings still run.
- The git tool shows only the files and history of the repository that the folder belongs to. It stops with a message when a repository relies on files outside its own folder, such as objects borrowed from another clone. Linked worktrees and submodules work. Git's error messages are replaced with fixed ones.
- `ProjectScope` limits the stores to one project. The MCP server uses it when it is started for one project.
- Writing files and running shell commands must be turned on.
- On Windows, the shell tool reads each line of output as UTF-8, or in the console's code page when it isn't valid UTF-8.
- In offline mode, addresses that aren't on this machine are refused.

## Extending

| To add | Implement | Register it in |
| --- | --- | --- |
| a model client | `ILLMClient` | `SamayAgent.createLlm` |
| an agent tool | `ITool` | `DefaultTools.forPolicy` |
| another store | `IMemoryStore`, `ILearningStore` and `IAuditLog` | `SamayAgent.createWith` |
| an MCP tool | `McpTool` | `McpTools.create` |

# Architecture

Every library depends only on `Samay.Core`, which knows nothing about SQLite or HTTP. `Samay.Agent` puts them together, and `Samay.Cli` runs the agent and the MCP server.

| Library | What it does |
| --- | --- |
| `Samay.Core` | the data types, the interfaces the other libraries implement (`Ports.fs`), settings, and the agent loop |
| `Samay.Memory` | stores everything in one SQLite file, and searches it |
| `Samay.Providers` | clients for OpenAI-compatible servers, Anthropic and embeddings, and a mock for tests |
| `Samay.Tools` | file, read-only git and shell tools, and a code scan |
| `Samay.Agent` | builds an agent from the settings; memory tools and the folder indexer |
| `Samay.Mcp` | the MCP server: JSON-RPC 2.0, one message per line, over stdin and stdout |

## Data

The tables are `memories`, `workflows`, `failures` and `audit_events`. Older databases are upgraded when they are opened. A workflow is stored as verified only if it has evidence.

## Search

- **Notes and documents** are scored by vector similarity and by how many of the query's words they contain.
- **Failures and workflows** are scored by shared words.
- The built-in embedder hashes words into a vector. It works offline but mostly matches exact words. An embeddings server replaces it.

## Indexing

Each file gets one entry with its first 1,500 characters. Longer code, Markdown, HTML, SQL and shell files are also stored in full, in chunks:

| Kind | Chunk size | Split at |
| --- | --- | --- |
| `code-chunk` | up to 120 lines or 4,000 characters, with some overlap | lines |
| `doc-chunk` | up to 2,000 characters | Markdown headings where possible |

A new run replaces changed entries and removes those of deleted files, in one transaction. Entries of files that couldn't be read are kept.

## Safety

- File tools resolve symbolic links first, and refuse paths outside the workspace.
- Writing files and running shell commands must be turned on.
- In offline mode, addresses that aren't on this machine are refused.

## Extending

| To add | Implement | Register it in |
| --- | --- | --- |
| a model client | `ILLMClient` | `SamayAgent.createLlm` |
| an agent tool | `ITool` | `DefaultTools.forPolicy` |
| another store | `IMemoryStore`, `ILearningStore` and `IAuditLog` | `SamayAgent.createWith` |
| an MCP tool | `McpTool` | `McpTools.create` |

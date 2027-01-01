# Samay

[![CI](https://img.shields.io/github/actions/workflow/status/kdsmith18542/samay/ci.yml?branch=main&label=CI)](https://github.com/kdsmith18542/samay/actions/workflows/ci.yml?query=branch%3Amain)
[![License](https://img.shields.io/github/license/kdsmith18542/samay)](LICENSE)
[![.NET 10 and 11](https://img.shields.io/badge/.NET-10%20%7C%2011-512BD4)](https://dotnet.microsoft.com/download)

A local memory for coding agents that remembers what failed and what was proven to work.

Samay is an MCP server for Claude Code, OpenCode, Cline and other MCP clients. An agent can look up failed attempts before it tries a fix, and find the steps that worked last time. Everything is stored in one SQLite file on your machine.

- **Failed attempts.** Record what didn't work and why, and search it before trying again. `samay ask` also injects matching failures and workflows into the agent's context automatically.
- **Automatic capture.** A Claude Code hook records failed shell commands without the agent choosing to.
- **Automatic recall.** In Claude Code and OpenCode, each prompt gets the past failures and workflows that fit it, without a tool call. Nothing is added when nothing fits.
- **Private files.** On Linux and macOS, only your user account can read the database, its backups and a settings file with an API key.
- **Secrets redacted.** Common keys, tokens and credential assignments are removed before anything is stored.
- **Proven workflows.** A workflow counts as verified only when it comes with evidence, such as a test run or a commit. A failure can be linked to the workflow that solved it, and searches show that solution.
- **Project notes and documents.** Store decisions, and index a folder of code and Markdown to search its full text.
- **Local and offline.** The built-in embedder is a small local neural model. No model server, GPU, account or network connection is needed.
- **.NET libraries.** The memory store, model clients, file tools and agent loop can be used on their own.

Samay is a command-line tool, `samay`, and a set of F# libraries, both for .NET 10 and .NET 11. It is in development: nothing is published on NuGet yet, and options and the API may change. The [changelog](CHANGELOG.md) lists what it has.

## Install

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download). To build the package from this repository and install the `samay` command:

```sh
dotnet pack -c Release -o artifacts/packages
dotnet tool install --global Samay.Cli --source artifacts/packages
```

With only the .NET 10 SDK, [set `SamayTfm` first](docs/development.md#building-and-testing). To run Samay on a machine without .NET, build a self-contained binary; see [Offline installation](docs/offline.md).

## Quick start

Add Samay to your MCP client:

```json
{
  "mcpServers": {
    "samay": {
      "command": "samay",
      "args": ["mcp"]
    }
  }
}
```

For OpenCode, add a local server to `~/.config/opencode/opencode.jsonc`:

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "servers": {
      "samay": {
        "type": "local",
        "command": ["samay", "mcp"]
      }
    }
  }
}
```

`opencode mcp list` should then show `samay connected`.

The client then has these tools:

| Tools | Use |
| --- | --- |
| `failure_record`, `failure_get`, `failure_search`, `failures_list`, `failure_link` | remember what didn't work, fetch or search it, and link a failure to the workflow that solved it |
| `workflow_record`, `workflow_get`, `workflow_search` | remember what worked, with evidence; `workflow_record` can link the failure it solved |
| `memory_store`, `memory_search`, `memory_recent`, `memory_get`, `memory_delete` | project notes and decisions; `memory_recent` skips index entries unless asked |
| `project_context`, `project_stats` | failed attempts, notes and workflows for a task, and counts including repeated failures |

To record failed Claude Code shell commands and recall them automatically, install the hook:

```sh
samay hook install claude
```

It adds `PostToolUse`, `PostToolUseFailure` and `UserPromptSubmit` entries to `~/.claude/settings.json` and keeps any settings or hooks that are already there. The hook uses the name of the folder Claude Code was started in as the project id, like `samay index` and `samay ask`.

### Automatic recall

The same hook adds past failures and workflows that fit a prompt when you send it. In OpenCode 2, a plugin does this:

```sh
samay hook install opencode
```

At most three notes and 1,500 characters are added to a prompt. To see what a prompt would get, run `samay recall "the docker build fails"` in the project's folder. `SAMAY_RECALL=false` turns recall off; [Automatic recall](docs/command-line.md#automatic-recall) has the details.

Recall searches only the project named after the open folder. Agents that record failures and workflows through MCP have to pass that name as `projectId`, so add a line to your `CLAUDE.md` or `AGENTS.md`:

```text
When you call samay tools, pass this folder's name as projectId.
```

### One project at a time

`samay mcp` serves every project, so an agent can also find what worked elsewhere. To limit the server to the project it is started in, add `--project .` to its arguments:

```json
"args": ["mcp", "--project", "."]
```

For OpenCode, use `"command": ["samay", "mcp", "--project", "."]`. The server then reads, stores and deletes only records of the project named after that folder. Notes stored earlier without a `projectId` belong to the project `default`, and aren't shown. Automatic recall searches the same project, so the agent doesn't have to pass a `projectId`. [Limiting the MCP server](docs/command-line.md#limiting-the-mcp-server-to-one-project) has the details.

The same memory is available from the shell:

```sh
# Record a failed attempt, and find it again
samay failures record --title "WAL mode on a network drive" --error "database is locked" --attempt "Raised the timeout"
samay failures search "database is locked"

# Link the failure to the workflow that solved it
samay workflows record --title "Use a local SQLite file" --plan "Move the database off the network share" --result "WAL works" --evidence "tests pass" --resolves-failure 1

# Index a folder and search its full text
samay index --project ./docs --project-id docs
samay memory search "how are keys rotated" --project-id docs
```

The [command-line reference](docs/command-line.md) lists every command, option and setting.

## Use the libraries

```fsharp
open Samay.Core
open Samay.Agent

let config = Config.load None            // defaults, then ~/.samay/config.json, then SAMAY_* variables
let agent = SamayAgent.create config     // SQLite store, model client and tools

let result =
    agent.AskAsync("my-project", "Explain how the build is set up", workingDirectory = "/path/to/repo")
    |> fun t -> t.Result

printfn "%s" result.Answer
```

The agent needs a model server with an OpenAI-compatible API, such as llama.cpp, Ollama or LM Studio, or an Anthropic API key. The contracts are in `Samay.Core`, so every part can be replaced. See [Architecture](docs/architecture.md).

## Limitations

- The built-in local embedder is a small static neural model. For larger or domain-specific embeddings, set `SAMAY_EMBEDDINGS_URL` to an embeddings server.
- Failed commands are recorded automatically only through the Claude Code hook: other clients still have to call the tool.
- Automatic recall compares words and meaning, so it can miss a note that fits or add one that doesn't help.
- Secret redaction covers common token shapes and credential assignments and is best-effort.
- Shell commands aren't sandboxed once `--allow-shell` is given. Shell commands and file writes are off by default.
- At most 500 files are indexed unless `--max-files` is given, and files over 256 KB are skipped.

## Documentation

| Page | Contents |
| --- | --- |
| [Command-line reference](docs/command-line.md) | every command and setting of `samay`, and its JSON output |
| [Architecture](docs/architecture.md) | the libraries, the data model, search and the MCP server |
| [Offline installation](docs/offline.md) | installing on a machine without internet access |
| [Proving it](docs/prove.md) | the four-week trial and how repeated failures are counted |
| [Plan](docs/plan.md) | what is done and what comes next |
| [Development](docs/development.md) | building, testing and packaging |

## Security

Please report vulnerabilities privately. The [security policy](SECURITY.md) explains how.

## License

MIT License. See [LICENSE](LICENSE). The bundled embedding model is covered by [third-party notices](THIRD-PARTY-NOTICES.md).

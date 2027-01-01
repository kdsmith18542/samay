# Command-line reference

Run `samay --help` for the list of commands and options.

| Command | What it does |
| --- | --- |
| `samay mcp` | run the MCP server over stdio, for all projects or [for one](#limiting-the-mcp-server-to-one-project) |
| `samay memory add\|search\|recent\|get\|delete` | manage project notes |
| `samay failures search\|list\|record\|get\|delete\|link` | manage failed attempts, view or delete one, and link one to its solution |
| `samay workflows search\|record\|get\|delete` | manage workflows; `record` marks one verified only with `--evidence`, and `--resolves-failure ID` links the failure it solved |
| `samay stats` | summarize memories, failures, repeated failures and workflows |
| `samay backup` | copy the SQLite database to a consistent backup file |
| `samay recall "PROMPT"` | print the past failures and workflows that fit a prompt; reads the prompt from stdin when it isn't given |
| `samay hook claude` | handle one Claude Code hook event from stdin |
| `samay hook install claude` | add the capture and recall hooks to Claude Code's settings file |
| `samay hook uninstall claude` | remove Samay's hooks from Claude Code's settings file |
| `samay hook status claude` | report whether the hooks are installed |
| `samay hook install\|uninstall\|status opencode` | manage the OpenCode plugin for automatic recall |
| `samay index` | index a folder |
| `samay ask "PROMPT"` | run the agent on a prompt; needs a model server, or `--mock` |
| `samay doctor` | check the settings, database, hooks and plugin; add `--json` for JSON output |
| `samay init` | write a default settings file; an existing one is left unchanged |
| `samay version` | print the version |

| Option | Meaning |
| --- | --- |
| `--db FILE` | the database file |
| `--data-dir DIR` | the data folder, which holds `samay.db` |
| `--config FILE` | the settings file |
| `--project DIR` | the folder for `index`, `ask` and `recall` (default: the current folder) |
| `--project DIR`, `--project-id ID` with `mcp` | the one project to serve (default: all) |
| `--project-id ID` | the project; `index`, `ask`, `recall` and `hook claude` use the folder's name by default, and commands that store something use `default` |
| `--title`, `--description`, `--tags a,b` | the title, description and tags of a new record |
| `--content`, `--kind`, `--importance N` with `memory add` | the note's text, its kind (default `note`) and its importance from 0 to 1 (default 0.5) |
| `--error`, `--attempt` with `failures record` | why it failed, and what was tried |
| `--plan`, `--result`, `--evidence` with `workflows record` | the steps, their result and the proof that they worked; `--no-verify` records the workflow as unverified |
| `--limit N` | the most results to return |
| `--workflow ID` | the workflow to link in `samay failures link` |
| `--resolves-failure ID` | the failure that a new workflow solved |
| `--resolved-by-workflow ID` | the workflow that already solved a newly recorded failure |
| `--include-index` | let `memory recent` include indexed files and chunks |
| `--since WHEN` | stats window: a date like `2027-01-01` or a duration like `24h`, `7d` or `2w` |
| `--settings FILE` | the Claude Code settings file for `samay hook install claude` (default `~/.claude/settings.json`) |
| `--hook-command CMD` | the command stored by `hook install` / `hook uninstall` (default `samay hook claude`); for `opencode`, the program that the plugin runs (default `samay`) |
| `--no-recall` | let `samay hook install claude` add only the capture hooks, and remove the recall hook |
| `--plugins-dir DIR` | the OpenCode plugin folder (default `~/.config/opencode/plugins`) |
| `--max-files N` | the most files that `index` reads (default 500) |
| `--max-steps N` | the most steps that `ask` takes |
| `--allow-write`, `--allow-shell` | let `ask` write files or run shell commands |
| `--offline` | refuse model and embeddings addresses that aren't on this machine |
| `--mock` | use a mock model, without a model server |
| `--json` | print JSON |

The exit code is 0 on success, including when a search finds nothing, 2 for wrong usage and 1 for other errors. Errors go to stderr.

Output to a file or another program is UTF-8 on every system. Windows PowerShell and PowerShell decode the output of programs with the console's code page; to pass on text with accents or other scripts, run `[Console]::OutputEncoding = [Text.Encoding]::UTF8` first.

## Limiting the MCP server to one project

| Command | Projects it serves |
| --- | --- |
| `samay mcp` | all; `projectId` selects one, and records stored without it go to `default` |
| `samay mcp --project DIR` | the one named after the folder; `.` is the folder that the MCP client starts the server in |
| `samay mcp --project-id ID` | the one with this id |

A limited server uses its project for every tool, so the tools have no `projectId` parameter, and a call with another project's id is refused. Records of other projects are reported as not found, also when their id is given. Folders with the same name share a project; give them different ids with `--project-id`.

The `samay` commands themselves, such as `samay memory get ID`, work on all projects.

## Indexing a folder

```sh
samay index --project ./docs --project-id docs --db ./docs.db --json
samay memory search "how are keys rotated" --project-id docs --db ./docs.db --limit 5 --json
```

Each hit has `record.title`, such as `guide.md [lines 12-40]`, `record.content` with the exact text, and `score`. Without hits, the output is `[]`.

Indexing again makes the index match the folder: changed files are replaced and deleted files are removed. Notes, workflows and failures don't change. Use one project id per folder, because indexing a second folder under the same id replaces the first one's index.

At most 500 files are indexed unless `--max-files` is given, and files over 256 KB are skipped. JSON, YAML, TOML and CSS files are searchable by their first 1,500 characters only. Code and text formats include F#, C#, TypeScript, JavaScript, Python, Go, Rust, Java, C/C++, Kotlin, Swift, Ruby, PHP, Scala, Lua, Zig, PowerShell, Markdown, MDX, HTML, SQL, shell and plain text.

## Claude Code hooks

`samay hook install claude` adds the hook for failed commands and for [automatic recall](#automatic-recall) to `~/.claude/settings.json` (or `$CLAUDE_CONFIG_DIR/settings.json`). Existing settings and hooks are kept, and running it again changes nothing. `samay hook uninstall claude` removes the Samay hook while keeping other settings and hooks. `samay hook status claude` exits 0 when both capture hooks are installed and 1 otherwise, and says whether recall is installed.

The hook runs `samay hook claude` after Claude Code tool calls. It records failed `Bash`/shell commands, including `PostToolUseFailure` events and `PostToolUse` responses with a nonzero exit code. Successful commands, other tools and interrupted commands are ignored. The name of the folder that Claude Code was started in is the project id, also for commands that run in a subfolder, unless `--project-id` is passed in the hook command. The hook writes nothing on success; use `--json` on `samay hook claude` to print the stored failure.

Common secrets are replaced with `[REDACTED]` before any memory, workflow, failure or audit event is stored:

- API keys, tokens, private keys, webhook addresses, and authorization and cookie headers
- assignments such as `password=...`, `PGPASSWORD=...`, `DB_PASS=...` and `dbPassword: ...`, also in JSON
- passwords in URLs, and in options such as `--password ...`, `--token ...`, `curl -u user:...`, `mysql -p...`, `sshpass -p ...`, `docker login -p ...` and `redis-cli -a ...`

Redaction is best-effort: a password in a form that isn't listed can still be stored. Entries stored by an earlier version aren't changed.

## Automatic recall

When you send a prompt, Samay looks for failures and workflows of the same project that fit it and adds them as short notes next to the prompt. The agent doesn't have to call a tool.

| | Claude Code | OpenCode 2 |
| --- | --- | --- |
| Turn on | `samay hook install claude` | `samay hook install opencode` |
| Turn off | `samay hook install claude --no-recall` | `samay hook uninstall opencode` |
| Installed as | a `UserPromptSubmit` hook in `~/.claude/settings.json` | the plugin `samay-recall.js` in `~/.config/opencode/plugins` |

`SAMAY_RECALL=false`, or `"recall": { "enabled": false }` in the settings file, turns it off for both.

**What is added.** At most three notes of one line each and 1,500 characters in total, or nothing when nothing fits. A note gives the date, the command or title, the error and, when one is linked, the workflow that solved it. Failures that repeat each other are shown once. The notes are introduced as records of earlier work, not instructions. OpenCode keeps them in the message's metadata and sends them with the message; the prompt you see doesn't change.

**Which project.** Claude Code recalls the project named after the folder it was started in, and OpenCode the one named after its open folder. Failures that the hook captured outside that folder are left out while the folder they ran in exists, because another project can have the same name; failures and workflows recorded through MCP or the command line have no folder, so give projects with the same folder name different ids. The MCP tools store under `default` unless `projectId` is given or the server is [limited to a project](#limiting-the-mcp-server-to-one-project).

**Delay.** The prompt waits for the notes. When `samay` is missing, fails or finds its database locked, the prompt goes on without them. The Claude Code hook gives up after 2 seconds and the OpenCode plugin after 3.

**Secrets.** Stored text is redacted again before it is added, because entries from older versions may hold secrets. Recall compares text with the built-in embedder, so the prompt isn't sent to an embeddings server.

The newest 1,000 failures and 1,000 workflows of the project are searched. `samay recall "PROMPT"` prints what a prompt would get.

## Linking a failure to its solution

`samay failures link <failure-id> --workflow <workflow-id>` links a recorded failure to the workflow that solved it. The workflow must be in the same project. You can also link while recording the workflow with `samay workflows record ... --resolves-failure <failure-id>`, or while recording the failure with `samay failures record ... --resolved-by-workflow <workflow-id>`. Search and list output, the `failure_search`, `failure_get` and `failures_list` tools, and `project_context` show the linked workflow's result. `samay failures delete <id>` and `samay workflows delete <id>` delete a record; deleting a workflow clears links from failures that pointed to it.

## Stats and recent memories

`samay stats [--project-id ID] [--since WHEN] [--json]` prints counts of memories, notes, index entries, failures, linked failures and workflows, plus repeated failures. A failure counts as repeated when its embedding is at least 0.8 similar to an earlier failure in the same project. With `--since`, only failures in the window are counted, but each is compared with all earlier ones. Failures recorded by the capture hook are compared by their command and error output. The MCP `project_stats` tool returns the same numbers and also accepts `since`.

`samay memory recent` and the MCP `memory_recent` tool leave out indexed files and chunks by default. Pass `--include-index` or `includeIndex: true` to include them, or `--kind` / `kind` to show one memory kind.

`samay backup <path>` uses SQLite's online backup API to copy the current database, including recent writes in the WAL, to one consistent file. A file that is already at that path is replaced.

## Who can read the files

| | Linux and macOS | Windows |
| --- | --- | --- |
| database, and the `-wal` and `-shm` files beside it | your user account only; files from earlier versions are changed when a command opens the database | the permissions of their folder |
| backups | your user account only | the permissions of their folder |
| settings file | your user account only when `samay init` creates it, and any settings file that holds an API key | the permissions of its folder |
| folders that Samay creates | your user account only; existing folders don't change | the permissions of the folder above |

On Windows, your user folder, which holds `.samay`, is closed to other standard users by default. Check the permissions of another folder before you keep the database or an API key there.

On Linux and macOS, backups made by earlier versions keep their permissions. `chmod 600 FILE` closes one to other users. Files that belong to another user, and file systems without permissions, are left as they are.

## Settings

Later sources win: the defaults, then the settings file (`--config`, `$SAMAY_CONFIG` or `~/.samay/config.json`), then environment variables, then options. When `$SAMAY_DATA_DIR` is set, the default settings file is `config.json` in that folder.

`samay init` writes the defaults to the file given with `--config`, or to `~/.samay/config.json`. In a settings file, `dbPath` sets where the database is. `dataDir` doesn't move it, and neither does `$SAMAY_DATA_DIR` when the settings file has a `dbPath`, as files from `samay init` do.

| Variable | Setting | Default |
| --- | --- | --- |
| `SAMAY_DATA_DIR` | data folder | `~/.samay` |
| `SAMAY_DB_PATH` | database file | `samay.db` in the data folder |
| `SAMAY_OFFLINE` | refuse model and embeddings addresses that aren't on this machine | `false` |
| `SAMAY_PROVIDER_KIND` | `openai-compatible`, `anthropic` or `mock` | `openai-compatible` |
| `SAMAY_BASE_URL` | model server | `http://localhost:8080/v1` |
| `SAMAY_MODEL` | model name | `local-model` |
| `SAMAY_API_KEY` | model server's API key | none |
| `SAMAY_EMBEDDINGS_URL` | embeddings server, such as `http://localhost:8080/v1` | none; the built-in local neural embedder is used |
| `SAMAY_EMBEDDINGS_KIND` | `local` or `hash` when `SAMAY_EMBEDDINGS_URL` is not set | `local` |
| `SAMAY_EMBEDDINGS_MODEL` | embeddings model | `text-embedding-3-small` |
| `SAMAY_EMBEDDINGS_API_KEY` | embeddings server's API key | none |
| `SAMAY_EMBEDDINGS_DIMENSIONS` | vector length | `384` |
| `SAMAY_MAX_STEPS` | most steps the agent takes | `8` |
| `SAMAY_TEMPERATURE` | sampling temperature for `samay ask`, 0 or higher | `0.2` |
| `SAMAY_MAX_TOKENS` | longest answer of the model in tokens, for each step of `samay ask` | none: the model server decides, and Anthropic gets 1024 |
| `SAMAY_USE_MEMORY` | whether the agent searches the memory first | `true` |
| `SAMAY_MAX_CONTEXT_CHARS` | the most text the agent takes from the memory | `12000` |
| `SAMAY_RECALL` | add past failures and workflows to prompts | `true` |
| `SAMAY_RECALL_MAX_CHARS` | the most characters added to one prompt, up to 9,000 | `1500` |
| `SAMAY_ALLOW_WRITE`, `SAMAY_ALLOW_SHELL` | let the agent write files or run shell commands | `false` |

Samay sends no telemetry, and uses the network only for the servers you set.

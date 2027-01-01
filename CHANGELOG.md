# Changelog

## 0.1.0

Not published yet. Samay was rewritten as a local MCP memory server and a set of .NET libraries.

### New

- Automatic recall: each prompt in Claude Code and OpenCode 2 gets the past failures and workflows of the project that fit it, at most three notes and 1,500 characters. `samay hook install claude` adds it next to the capture hooks (`--no-recall` leaves it out), `samay hook install opencode` installs an OpenCode plugin, `samay recall` shows what a prompt would get, and `SAMAY_RECALL=false` turns it off. Run `samay hook install claude` again to add it to an existing installation.
- An MCP server with fifteen tools for failed attempts, workflows, project notes and stats. A workflow counts as verified only when evidence is recorded, a failure can be linked to the workflow that solved it, and `project_stats` counts repeated failures.
- The `samay` command: `mcp`, `ask`, `memory`, `index`, `workflows`, `failures`, `stats`, `hook`, `doctor`, `init` and `version`. `--mock` runs the agent offline.
- `samay memory recent` and `memory_recent` skip indexed files and chunks unless `--include-index` / `includeIndex` is used.
- A tagged GitHub release workflow builds self-contained .NET 11 binaries for Linux, macOS and Windows on x64 and Arm64, with checksums.
- Added `samay hook status claude`, MCP `failure_get` and `workflow_get`, linking a workflow while recording a failure, and `samay failures delete <id>` / `samay workflows delete <id>`.
- Stored timestamps are normalized to UTC, so stats `--since` filters compare correctly across time zones.
- Folder indexing covers additional code and text formats, including Kotlin, Swift, Ruby, PHP, Scala, Lua, Zig, PowerShell, MDX and plain text.
- `samay failures get <id>` and `samay workflows get <id>` show one record, and `samay doctor --json` prints its report as JSON and respects `--hook-command`.
- Searching older failures or workflows recomputes and saves missing embeddings for next time.
- Single-file release binaries bundle the SQLite native library and smoke-test the database at publish time.
- `samay backup <path>` copies the database consistently, including recent WAL writes.
- Partial `embeddings` objects in config files load correctly, `SAMAY_EMBEDDINGS_KIND` selects `local` or `hash`, and `--hook-command` sets the command stored by Claude Code hook install/uninstall.
- `memory recent` and `memory_recent` accept a `--kind` / `kind` filter.
- `samay hook claude` records failed Claude Code shell commands automatically; `samay hook install claude` adds it to Claude Code's settings, and `samay hook uninstall claude` removes it.
- `samay ask` agent tools can record failed attempts, workflows and links as well as search them.
- `samay doctor` shows memory, failure and workflow counts plus whether the Claude Code hook is installed.
- SQLite connections wait briefly with `busy_timeout` so the capture hook and MCP server can write at the same time.
- The release workflow runs tests and package checks before publishing binaries.
- `samay index` stores the full text of code, Markdown, HTML, SQL and shell files. Indexing again removes deleted files, and saves all changes together.
- The built-in embedder is now a local neural model: 64-dimension static token embeddings from `potion-base-2M` (Model2Vec), stored in `Samay.Memory` and run offline on the CPU. The hash embedder stays available as a baseline.
- Failure and workflow search now combine the local embeddings with shared-word matching, so reworded error queries find earlier failed attempts.
- The agent loop injects matching failed attempts and working workflows into its context automatically.
- `samay stats` and MCP `project_stats` count repeated failures and accept a `--since` / `since` date or duration window; see [Proving it](docs/prove.md).
- Packages include the README and third-party notices.
- A recall benchmark for reworded questions runs in CI to compare embedders.
- Seven packages for .NET 10 and .NET 11: `Samay.Core`, `Samay.Memory`, `Samay.Providers`, `Samay.Tools`, `Samay.Agent`, `Samay.Mcp` and `Samay.Cli`.

### Fixed

- The MCP server reads and writes UTF-8 on every system, so text with accents or in other scripts is stored correctly on Windows. Text that was already stored incorrectly isn't repaired.
- The `samay` command prints UTF-8 to files and other programs, and every character to a Windows console.
- The git and shell tools of `samay ask` keep accents and other scripts in what commands print on Windows, and the git tool shows file names with such characters instead of escape codes.
- `SAMAY_TEMPERATURE` and `SAMAY_MAX_TOKENS`, and `temperature` and `maxTokens` in the settings file, apply to `samay ask`. By default the model server now decides the longest answer. Settings files written by an earlier `samay init` contain `"maxTokens": 1024`, which is now used: set it to `null` for no limit.
- The repository builds with .NET 10 SDK 10.0.1xx, which Linux distributions ship.
- `samay init` leaves an existing settings file unchanged.
- The capture hook stores a command that failed in a subfolder under the project Claude Code was started in, not under the subfolder's name. Failures already stored keep their project.
- Stats with `--since` / `since` count a failure as repeated when it matches one from before the window.
- Failures recorded by the capture hook are compared by their command and error output, so unrelated commands no longer count as repeats. Existing databases are updated when they are opened, and their repeat counts can change.
- The MCP server answers bad values, malformed requests and failed tool calls with an error instead of stopping, and long sessions no longer overflow the stack.

### Security

- On Linux and macOS, the database, its backups and a settings file with an API key can be read only by your user account. Existing databases and settings files are changed when they are opened; backups made earlier are not. On Windows, files keep the permissions of their folder. See [Who can read the files](docs/command-line.md#who-can-read-the-files).
- `samay mcp --project DIR` and `--project-id ID` limit the MCP server to one project: it can't read, link or delete records of other projects, also by id. Without them, it serves all projects as before.
- Git inspection shows only the repository's own files and history, and stops with a message when a repository relies on files outside its folder, as clones made with `--shared`, `--reference` or `--separate-git-dir` do. Linked worktrees and submodules work as before.
- Git inspection ignores repository-supplied programs, and always runs the git that is installed on `PATH`. It needs git 2.31 or later, doesn't download missing objects, and shows a submodule as changed only when it is at another commit.
- Redaction also covers names such as `PGPASSWORD`, `DB_PASS` and `dbPassword`, passwords in command-line options and `curl -u`, cookies, escaped JSON, more service tokens and webhook addresses. The capture hook redacts before it shortens text.
- Common API keys, tokens, private keys, authorization headers and credential assignments are redacted before memories, workflows, failures and audit events are stored. Redaction is best-effort.
- File tools stay inside the workspace, including through symbolic links. File writes and shell commands are off by default.
- `SAMAY_OFFLINE=true` refuses model and embeddings addresses that aren't on this machine. No telemetry is sent.

### Removed

- The HTTP API and the VS Code extension. Their code is in the Git history, up to commit `cc31c95`.

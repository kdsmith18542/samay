# Security policy

## Supported versions

Samay is early (0.1.0) and has no tagged or published release yet. Security fixes land on the
default branch (`main` once the modular branch is merged) and in the next version. `legacy/` is
not built, tested or shipped, and receives no fixes.

## Reporting a vulnerability

Please do not report a vulnerability in a public issue, merge request or discussion.

This repository is hosted on GitLab. Open a **confidential** issue at
<https://gitlab.com/grywrm1337/samay/-/issues/new> and tick **This issue is confidential** before
submitting. If you cannot create a confidential issue, open a minimal public issue asking for a
private channel, without details of the problem.

Please include:

- the commit or version, the .NET SDK version, and the operating system
- the command, configuration or MCP messages needed to reproduce the problem
- what an attacker could do with it

Do not include real API keys, tokens, private data or your `~/.samay/samay.db`. Use a temporary
database (`--db /tmp/samay-test.db`) and `--mock` for examples. This is a best-effort project with
no response-time guarantee; please keep the report private until a fix is available.

## What counts as a vulnerability

For example:

- a file tool that reads or writes outside the workspace (including through symlinks), or writes
  when writes are disabled
- the git or shell tool doing more than documented, or the shell tool running while disabled
- `SAMAY_OFFLINE=true` accepting a non-loopback provider or embedding URL
- API keys or memory contents leaking into diagnostics, MCP stdout or error messages
- a malformed MCP message or malicious repository causing code execution, unbounded memory use or
  a crash loop
- SQLite handling that lets one project read or delete another project's memories
- a release package or tool containing unexpected files or commands (once packages are published)

These are documented limits, not vulnerabilities by themselves:

- Shell commands are not sandboxed once `--allow-shell` is enabled. File writes and shell commands
  are off by default. See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) and the README.
- Agents can be influenced by untrusted text in prompts, files or repositories; tool permissions
  are the boundary.
- Secrets are not yet redacted before memories are stored. That work is planned in
  [docs/PLAN.md](docs/PLAN.md).
- Remote LLM and embedding providers you configure receive the prompts and content sent to them.
  Samay has no telemetry and makes no network calls unless a remote provider or embedding URL is
  configured. `SAMAY_OFFLINE=true` checks URLs, not OS-level network access.
- An embedding API key was previously committed and scrubbed from the tree; it still exists in git
  history. Rotate it and consider history rewriting before making the repository public. See
  [legacy/README.md](legacy/README.md) and [docs/PLAN.md](docs/PLAN.md).

## Supported code

Only the projects in `Samay.sln` under `src/` are supported. `legacy/` is reference material only;
see [legacy/README.md](legacy/README.md).

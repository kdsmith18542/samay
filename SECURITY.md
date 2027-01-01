# Security policy

## Supported versions

Samay is in development and has no published version yet. Security fixes go into the `main` branch.

## Reporting a vulnerability

Please don't report a vulnerability in a public issue, pull request or discussion. [Report it privately on GitHub](https://github.com/kdsmith18542/samay/security/advisories/new) instead. You need a GitHub account, and only you and the maintainer can see the report.

Please include:

- the commit or version, the .NET version and the operating system
- the command, settings or MCP messages that show the problem
- what an attacker could do with it

Don't send real API keys or your own `samay.db`. Use a temporary database (`--db /tmp/samay-test.db`) and `--mock` for the example.

The maintainer will answer in the report, and you can work on the fix together there. Please keep the problem private until a fix is out. The published advisory can credit you if you like.

## What counts as a vulnerability

For example:

- a file tool that reads or writes outside the workspace, including through symbolic links, or writes when writing is off
- a git tool that shows files or history from outside the repository
- a git or shell tool that does more than documented, or a shell tool that runs while it is off
- `SAMAY_OFFLINE=true` accepting a model or embeddings address that isn't on this machine
- API keys or stored memories that leak into error messages or output
- a malformed MCP message or a malicious repository that runs code or uses up memory
- one project reading or deleting another project's memories through `samay ask`, or through an MCP server limited to a project with `--project` or `--project-id`

These limits are known and documented, so they aren't vulnerabilities by themselves:

- Shell commands aren't sandboxed once `--allow-shell` is given.
- On Linux and macOS, Samay takes away other users' access to the database, its backups and a settings file with an API key. On Windows, files have the permissions of the folder they are in: your user folder is private by default, other folders may not be. Administrators can read the files on every system.
- An MCP server started without `--project` or `--project-id` serves every project, and so does the command line. All projects share one database file, which any program running as you can read.
- The git tool runs programs from your own git settings, such as Git LFS filters.
- Text in prompts, files and repositories can influence an agent. The tool permissions are the boundary.
- Secrets are redacted before memories, workflows, failures and audit events are stored. Redaction is best-effort and does not cover every possible format.
- A model or embeddings server that you set receives what is sent to it. `SAMAY_OFFLINE=true` checks addresses, not the system's network access.

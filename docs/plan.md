# Plan

Samay helps a coding agent avoid repeating a fix that already failed. The MCP server is the main way to use it, and the .NET libraries are what it is built on.

| Milestone | Contents | Status |
| --- | --- | --- |
| Trustworthy core | failure search, workflows with evidence, safe file tools, full-text indexing | done |
| Capture and recall | record failed commands automatically, recall them with each prompt, remove secrets before storing, search by meaning without a server, link a failure to what solved it | done |
| Prove it | count repeated failures with Samay and without it, on real projects | in progress: the [trial guide](prove.md) and the stats are ready; the four-week trial comes next |
| Release | binaries that don't need the .NET SDK | in progress: the release workflow is ready; the first release comes next |

An HTTP API, a VS Code extension and a fully autonomous mode aren't planned.

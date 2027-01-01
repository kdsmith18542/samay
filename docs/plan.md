# Plan

Samay does one thing: it stops a coding agent from repeating a fix that already failed. The MCP server is the product, and the .NET libraries are what it is built on.

| Milestone | Contents | Status |
| --- | --- | --- |
| Trustworthy core | failure search, workflows with evidence, safe file tools, full-text indexing | done |
| Capture and recall | record failed commands automatically, remove secrets before storing, search by meaning without a server, link a failure to what solved it | done |
| Prove it | count repeated failures with Samay and without it, on real projects | in progress: trial guide and time-window stats are ready; needs four weeks of real use |
| Release | binaries that don't need the .NET SDK | in progress: release workflow is ready; first tagged release pending |

An HTTP API, a VS Code extension and a fully autonomous mode aren't planned.

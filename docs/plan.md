# Plan

Samay does one thing: it stops a coding agent from repeating a fix that already failed. The MCP server is the product, and the .NET libraries are what it is built on.

| Milestone | Contents | Status |
| --- | --- | --- |
| Trustworthy core | failure search, workflows with evidence, safe file tools, full-text indexing | done |
| Capture and recall | record failed commands automatically, remove secrets before storing, search by meaning without a server, link a failure to what solved it | in progress: capture hooks, redaction, failure links and the recall benchmark are done; a local neural embedder is next |
| Prove it | count repeated failures with Samay and without it, on real projects | later |
| Release | binaries that don't need the .NET SDK | later |

An HTTP API, a VS Code extension and a fully autonomous mode aren't planned.

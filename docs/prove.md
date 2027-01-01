# Proving it

Samay exists to stop a coding agent from repeating a fix that already failed. The **Prove it** milestone checks that on real projects over four weeks.

## Trial

1. Pick the projects you work on most days.
2. **Baseline (week 1):** use your agent normally without Samay, relying on its built-in memory. Count failed shell commands and how many repeat an earlier failed command or approach.
3. **With Samay (weeks 2–4):** install Samay, add the MCP server to your client, run `samay hook install claude` to capture failed shell commands, and use `failure_search`, `project_context`, `workflow_record` and `failure_link` during normal work.
4. Each Friday, save `samay stats --project-id <id> --since 7d --json` and note the failure count, repeated count, repeat rate, linked failures and workflows.
5. After four weeks, compare the repeat rate (repeated failures divided by all failures) with the baseline. Continue if Samay clearly lowers it. Otherwise keep Samay as a personal tool and stop product work.

## Counting repeats

- With Samay, a failure counts as repeated when its embedding has at least 0.8 cosine similarity to an earlier failure in the same project, including failures from before the `--since` window. Failures recorded by the capture hook are compared by their command and error output. `samay stats` and the MCP `project_stats` tool report this as `repeatedFailures` and `repeatRate`.
- In the baseline, use the same definition from session logs: a failed command or approach that was tried again after failing earlier in the same project.
- Compare repeat rates rather than raw totals, because the amount of work changes from week to week.

## Commands

```sh
# Set up capture for Claude Code
samay hook install claude

# Weekly numbers for one project
samay stats --project-id my-project --since 7d --json

# Same window across all projects
samay stats --since 2w
```

`--since` accepts a date such as `2027-01-01`, or a duration such as `24h`, `7d` or `2w`.

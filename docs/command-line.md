# Command-line reference

Run `samay --help` for the list of commands and options.

| Command | What it does |
| --- | --- |
| `samay mcp` | run the MCP server over stdio |
| `samay memory add\|search\|recent\|get\|delete` | manage project notes |
| `samay failures search\|list\|record` | manage failed attempts |
| `samay workflows search\|record` | manage workflows; `record` marks one verified only with `--evidence` |
| `samay index` | index a folder |
| `samay ask "PROMPT"` | run the agent on a prompt; needs a model server, or `--mock` |
| `samay doctor` | check the settings and the database |
| `samay init` | write a default settings file |
| `samay version` | print the version |

| Option | Meaning |
| --- | --- |
| `--db FILE` | the database file |
| `--data-dir DIR` | the data folder, which holds `samay.db` |
| `--config FILE` | the settings file |
| `--project-id ID` | the project; `index` and `ask` use the folder's name by default, and commands that store something use `default` |
| `--limit N` | the most results to return |
| `--json` | print JSON |

The exit code is 0 on success, including when a search finds nothing, 2 for wrong usage and 1 for other errors. Errors go to stderr.

## Indexing a folder

```sh
samay index --project ./docs --project-id docs --db ./docs.db --json
samay memory search "how are keys rotated" --project-id docs --db ./docs.db --limit 5 --json
```

Each hit has `record.title`, such as `guide.md [lines 12-40]`, `record.content` with the exact text, and `score`. Without hits, the output is `[]`.

Indexing again makes the index match the folder: changed files are replaced and deleted files are removed. Notes, workflows and failures don't change. Use one project id per folder, because indexing a second folder under the same id replaces the first one's index.

At most 500 files are indexed unless `--max-files` is given, and files over 256 KB are skipped. JSON, YAML, TOML and CSS files are searchable by their first 1,500 characters only.

## Settings

Later sources win: the defaults, then the settings file (`--config`, `$SAMAY_CONFIG` or `~/.samay/config.json`), then environment variables, then options.

| Variable | Setting | Default |
| --- | --- | --- |
| `SAMAY_DATA_DIR` | data folder | `~/.samay` |
| `SAMAY_DB_PATH` | database file | `samay.db` in the data folder |
| `SAMAY_OFFLINE` | refuse model and embeddings addresses that aren't on this machine | `false` |
| `SAMAY_PROVIDER_KIND` | `openai-compatible`, `anthropic` or `mock` | `openai-compatible` |
| `SAMAY_BASE_URL` | model server | `http://localhost:8080/v1` |
| `SAMAY_MODEL` | model name | `local-model` |
| `SAMAY_API_KEY` | model server's API key | none |
| `SAMAY_EMBEDDINGS_URL` | embeddings server, such as `http://localhost:8080/v1` | none; the built-in embedder is used |
| `SAMAY_EMBEDDINGS_MODEL` | embeddings model | `text-embedding-3-small` |
| `SAMAY_EMBEDDINGS_API_KEY` | embeddings server's API key | none |
| `SAMAY_EMBEDDINGS_DIMENSIONS` | vector length | `384` |
| `SAMAY_MAX_STEPS` | most steps the agent takes | `8` |
| `SAMAY_TEMPERATURE`, `SAMAY_MAX_TOKENS` | the agent's sampling temperature and longest answer | see `samay init` |
| `SAMAY_USE_MEMORY`, `SAMAY_MAX_CONTEXT_CHARS` | whether the agent searches the memory first, and how much text it takes from it | see `samay init` |
| `SAMAY_ALLOW_WRITE`, `SAMAY_ALLOW_SHELL` | let the agent write files or run shell commands | `false` |

Samay sends no telemetry, and uses the network only for the servers you set.

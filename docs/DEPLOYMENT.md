# Air-gapped and local-first deployment

Everything in Samay runs without Docker and without internet access once installed. This guide covers
building release artifacts on a connected machine and moving them into an isolated environment.

## 1. Build artifacts (connected machine)

```bash
dotnet publish src/Samay.Cli/Samay.Cli.fsproj -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -o dist/samay
```

The output folder is self-contained (includes the .NET runtime and all dependencies). Copy `dist/samay/`
to the target machine — no SDK or package feed is required to run it.

For framework-dependent deployments (smaller, needs the .NET 11 runtime preinstalled):

```bash
dotnet publish src/Samay.Cli/Samay.Cli.fsproj -c Release -o dist/samay-fd
```

NuGet packages for embedding Samay in other .NET apps:

```bash
dotnet pack Samay.sln -c Release -o artifacts/packages
# copy artifacts/packages/*.nupkg into an offline feed folder on the target machine:
#   dotnet restore --source /opt/samay/nuget
```

## 2. Local model server

Samay talks to any OpenAI-compatible chat endpoint and optional `/embeddings` endpoint.

- **llama.cpp server** (`llama-server -m model.gguf --host 127.0.0.1 --port 8080 --ctx-size 32768`)
- **Ollama** (`OLLAMA_HOST=127.0.0.1:11434 ollama serve`, base URL `http://127.0.0.1:11434/v1`)
- **vLLM / LM Studio / TEI** — point `SAMAY_BASE_URL` at their `/v1` endpoint.

Choose a model with a large context window and tool-calling competence; the default prompt uses a plain
JSON tool protocol (`{"tool":"fs_read","arguments":{"path":"..."}}`), so models without native function
calling still work. Leave `SAMAY_EMBEDDINGS_URL` unset to use the built-in offline hash embedder, or
point it at a local `/v1` embeddings endpoint.

## 3. Configuration for an isolated install

Example `/etc/samay/config.json` (or `~/.samay/config.json`):

```json
{
  "dataDir": "/var/lib/samay",
  "dbPath": "/var/lib/samay/samay.db",
  "offline": true,
  "provider": {
    "kind": "openai-compatible",
    "baseUrl": "http://127.0.0.1:8080/v1",
    "model": "local-coder",
    "apiKey": null,
    "temperature": 0.2,
    "maxTokens": 2048
  },
  "agent": { "maxSteps": 8, "maxContextChars": 12000, "useMemory": true },
  "server": {
    "bindAddress": "127.0.0.1",
    "port": 5000,
    "requireAuth": true,
    "apiKeys": ["<long-random-key>"],
    "allowedRoots": ["/srv/projects"],
    "allowWrite": true,
    "allowShell": false
  }
}
```

`offline: true` rejects non-loopback provider/embedding URLs at startup. Any configured API key turns
authentication on; a non-loopback bind without keys refuses to start.

## 4. systemd units

`/etc/systemd/system/samay-api.service`:

```ini
[Unit]
Description=Samay local-first API
After=network.target

[Service]
ExecStart=/opt/samay/samay serve --config /etc/samay/config.json
Restart=on-failure
User=samay
Group=samay
# Hardening
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
ReadWritePaths=/var/lib/samay

[Install]
WantedBy=multi-user.target
```

`/etc/systemd/system/samay-llm.service` (example for llama.cpp):

```ini
[Unit]
Description=Local LLM server (llama.cpp)
After=network.target

[Service]
ExecStart=/opt/llama/llama-server -m /var/lib/samay/models/local-coder.gguf --host 127.0.0.1 --port 8080 --ctx-size 32768
Restart=on-failure
User=samay
NoNewPrivileges=true

[Install]
WantedBy=multi-user.target
```

MCP use does not need the API or a model server: configure the MCP client to run
`/opt/samay/samay mcp --db /var/lib/samay/samay.db`.

## 5. VS Code extension (optional client)

The extension runs on developer workstations and talks to `samay serve`:

```json
{
  "samay.backendUrl": "http://samay.internal:5000",
  "samay.apiKey": "<long-random-key>",
  "samay.enableRealTimeMonitoring": true,
  "samay.autoScanOnSave": true
}
```

Build the extension with `npm ci && npm run compile` and install the resulting `.vsix` offline if needed.

## 6. Security checklist

- [ ] Long random API keys set (`openssl rand -hex 32`); rotation is just editing the config and restarting.
- [ ] Bind to `127.0.0.1` unless TLS termination in front (reverse proxy) is in place; non-loopback requires auth.
- [ ] `allowedRoots` limited to the directories the agent may touch.
- [ ] `allowShell=false` unless the deployment explicitly needs command execution.
- [ ] `offline=true` for air-gapped installs.
- [ ] Audit log reviewed (`GET /api/audit`) and `/var/lib/samay` backed up.
- [ ] No telemetry leaves the machine; no external URLs are configured.

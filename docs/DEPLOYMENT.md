# Offline installation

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

Model servers are only needed for `samay ask` and for neural embeddings. The MCP server works without one.

## 3. Configuration

Example `~/.samay/config.json`:

```json
{
  "offline": true,
  "provider": {
    "kind": "openai-compatible",
    "baseUrl": "http://127.0.0.1:8080/v1",
    "model": "local-coder"
  },
  "tools": { "allowWrite": false, "allowShell": false }
}
```

`offline: true` rejects provider and embedding URLs that are not on this machine.

## 4. Connect an MCP client

Configure the client to run `/opt/samay/samay mcp --db /home/you/.samay/samay.db`, then check the setup with
`samay doctor`. Back up the `.db` file to keep your history.

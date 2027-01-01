# Offline installation

Build Samay on a machine with internet access, then copy it to the one without.

```sh
dotnet publish src/Samay.Cli -c Release -f net11.0 -r linux-x64 --self-contained true -p:PublishSingleFile=true -o dist/samay
```

`dist/samay` includes .NET, so the other machine needs nothing else. Use another [runtime identifier](https://learn.microsoft.com/en-us/dotnet/core/rid-catalog), such as `win-x64` or `osx-arm64`, for other systems.

On the other machine, check that it works, and set `samay mcp` up in your MCP client with the full path:

```sh
/opt/samay/samay doctor
```

Search by meaning works offline with the built-in local embedder. To use `samay ask`, run a local model server and [set its address](command-line.md#settings). Set `SAMAY_OFFLINE=true` to refuse any address that isn't on the machine.

Back up `~/.samay/samay.db` to keep your memory.

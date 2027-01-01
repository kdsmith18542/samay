# Offline installation

Tagged GitHub releases attach self-contained binaries for `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`, `win-x64` and `win-arm64`, with a `SHA256SUMS` file. They include .NET, so the target machine needs no SDK or runtime. Download the file for your system, verify it, make it executable and put it on your `PATH`:

```sh
sha256sum -c SHA256SUMS --ignore-missing
chmod +x samay-linux-x64
sudo mv samay-linux-x64 /opt/samay/samay
```

You can also build one on a machine with internet access, then copy it to the one without:

```sh
dotnet publish src/Samay.Cli -c Release -f net11.0 -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/samay
```

`dist/samay/samay` includes .NET and the SQLite native library, so the other machine needs nothing else. Use another [runtime identifier](https://learn.microsoft.com/en-us/dotnet/core/rid-catalog), such as `win-x64` or `osx-arm64`, for other systems.

On the other machine, check that it works, and set `samay mcp` up in your MCP client with the full path:

```sh
/opt/samay/samay doctor
```

Search by meaning works offline with the built-in local embedder. To use `samay ask`, run a local model server and [set its address](command-line.md#settings). Set `SAMAY_OFFLINE=true` to refuse any address that isn't on the machine.

Back up `~/.samay/samay.db` with `samay backup /path/to/backup.db` to keep your memory.

# Offline installation

A self-contained binary includes .NET and the SQLite native library, so the machine that runs it needs no SDK or runtime.

## Build the binary

On a machine with internet access and the .NET 11 SDK, run this in the repository:

```sh
dotnet publish src/Samay.Cli -c Release -f net11.0 -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/samay
```

The binary is `dist/samay/samay`, or `samay.exe` for Windows. For other systems, use another [runtime identifier](https://learn.microsoft.com/en-us/dotnet/core/rid-catalog), such as `linux-arm64`, `osx-arm64` or `win-x64`.

Tagged GitHub releases will attach the same binaries for Linux, macOS and Windows on x64 and Arm64, named like `samay-linux-x64`, with a `SHA256SUMS` file. No release is published yet. To check a download on Linux, run `sha256sum -c SHA256SUMS --ignore-missing`; on macOS, `shasum -a 256 -c SHA256SUMS --ignore-missing`.

## Install it

Copy the binary to the other machine. On Linux and macOS, install it in a folder on your `PATH`:

```sh
sudo mkdir -p /usr/local/bin
sudo install -m 755 samay /usr/local/bin/samay
samay doctor
```

On Windows, put `samay.exe` in a folder of your choice, add that folder to your `PATH`, and run `samay doctor` in a new terminal.

Then [add `samay mcp` to your MCP client](../README.md#quick-start). If the client doesn't find the command, use the full path, such as `/usr/local/bin/samay`.

## Use it offline

Search by meaning works offline with the built-in local embedder. To use `samay ask`, run a local model server and [set its address](command-line.md#settings). Set `SAMAY_OFFLINE=true` to refuse any address that isn't on the machine.

`samay backup /path/to/backup.db` copies the database, which is `~/.samay/samay.db` by default.

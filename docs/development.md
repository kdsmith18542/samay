# Development

## Layout

| Path | Contents |
| --- | --- |
| `src/Samay.Core` | domain model, ports, settings, task engine and agent loop |
| `src/Samay.Memory` | SQLite store, search and the bundled local neural embedder |
| `src/Samay.Providers` | model and embeddings clients |
| `src/Samay.Tools` | file, git and shell tools, and the code scan |
| `src/Samay.Agent` | puts the parts together; memory tools and the folder indexer |
| `src/Samay.Mcp` | the MCP server |
| `src/Samay.Cli` | the [`samay` command](command-line.md) |
| `tests` | unit tests, and the tests of the packages and the installed tool |

## Building and testing

The projects in `src` are built for .NET 10 and .NET 11, and the tests for .NET 11. You need the .NET 11 SDK:

```sh
dotnet build -c Release
dotnet test -c Release
```

With only the .NET 10 SDK, set `SamayTfm` first. Every command on this page then builds and runs for .NET 10 alone:

```sh
export SamayTfm=net10.0
```

In PowerShell, use `$env:SamayTfm = "net10.0"`.

To run the command from source:

```sh
dotnet run --project src/Samay.Cli -f net11.0 -- doctor --mock --data-dir /tmp/samay-dev
```

The tests use temporary databases and a mock model. They need no network, model server or GPU.

## Continuous integration

`.github/workflows/ci.yml` runs on every pull request and on every push to `main`:

- the unit tests on x64 Linux, Arm64 Linux, Intel macOS and Windows with .NET 11, and on x64 and Arm64 Linux with .NET 10. The x64 job uses the first .NET 10 SDK version band (10.0.1xx), which Linux distributions ship, and the Arm64 job the newest one
- the contents of the packages
- the installed `samay` command, including its MCP server, on the same machines and .NET versions as the unit tests

## Packages

`Samay.Cli` is the `samay` command. `Samay.Core`, `Samay.Memory`, `Samay.Providers`, `Samay.Tools`, `Samay.Agent` and `Samay.Mcp` are the libraries. All are built for .NET 10 and .NET 11, or for one version when `SamayTfm` is set. The version is set in `Directory.Build.props`, and must match the one in `src/Samay.Cli/Program.fs`. Nothing is published yet.

```sh
dotnet pack -c Release -o artifacts/packages
bash tests/package-test.sh artifacts/packages
```

To test the command, install it in a folder and run the test script. Uninstall it before installing the same version again.

```sh
dotnet tool install Samay.Cli --source artifacts/packages --tool-path artifacts/tool
dotnet fsi tests/tool-test.fsx artifacts/tool/samay
dotnet tool uninstall Samay.Cli --tool-path artifacts/tool
```

## Releases

Pushing a tag that matches the version in `Directory.Build.props`, such as `v0.1.0`, runs `.github/workflows/release.yml`. It first runs the tests and package checks, then builds self-contained single-file binaries for Linux, macOS and Windows on x64 and Arm64, checksums them and attaches them to a GitHub release.

module Samay.Core.Tests.ToolTests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Tools

let private mkTempDir () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-tools-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    dir

let private ctx dir allowWrite allowShell = {
    ProjectId = "test"
    WorkingDirectory = dir
    AllowWrite = allowWrite
    AllowShell = allowShell
    CancellationToken = CancellationToken.None
}

[<Fact>]
let ``policy rejects paths escaping the workspace`` () =
    let dir = mkTempDir ()
    match Policy.resolvePath dir "../outside.txt" with
    | Error msg -> Assert.Contains("outside the project workspace", msg)
    | Ok path -> Assert.Fail(sprintf "expected error, got %s" path)
    match Policy.resolvePath dir "/etc/passwd" with
    | Error _ -> ()
    | Ok path -> Assert.Fail(sprintf "expected error, got %s" path)
    match Policy.resolvePath dir "sub/file.txt" with
    | Ok path -> Assert.StartsWith(Path.GetFullPath dir, path)
    | Error msg -> Assert.Fail msg

[<Fact>]
let ``fs_write and fs_read roundtrip when write is allowed`` () : Task = task {
    let dir = mkTempDir ()
    let tools = ToolRegistry(DefaultTools.all ())
    let writeArgs = Map.ofList [ "path", "notes/todo.md"; "content", "hello samay" ]
    let! writeResult = tools.InvokeAsync("fs_write", writeArgs, ctx dir true false)
    Assert.False(writeResult.IsError)
    let! readResult = tools.InvokeAsync("fs_read", Map.ofList [ "path", "notes/todo.md" ], ctx dir false false)
    Assert.False(readResult.IsError)
    Assert.Equal("hello samay", readResult.Output)
}

[<Fact>]
let ``fs_write is denied when write is disabled`` () : Task = task {
    let dir = mkTempDir ()
    let tools = ToolRegistry(DefaultTools.all ())
    let! result = tools.InvokeAsync("fs_write", Map.ofList [ "path", "x.txt"; "content", "x" ], ctx dir false false)
    Assert.True(result.IsError)
    Assert.Contains("Write access is disabled", result.Output)
    Assert.False(File.Exists(Path.Combine(dir, "x.txt")))
}

[<Fact>]
let ``fs_search finds literal matches`` () : Task = task {
    let dir = mkTempDir ()
    Directory.CreateDirectory(Path.Combine(dir, "src")) |> ignore
    File.WriteAllText(Path.Combine(dir, "src", "a.fs"), "let answer = 42\n// TODO: remove me\n")
    File.WriteAllText(Path.Combine(dir, "README.md"), "nothing here\n")
    let tools = ToolRegistry(DefaultTools.all ())
    let! result = tools.InvokeAsync("fs_search", Map.ofList [ "query", "todo: remove" ], ctx dir false false)
    Assert.False(result.IsError)
    Assert.Contains("src/a.fs:2", result.Output)
    Assert.DoesNotContain("README.md", result.Output)
}

[<Fact>]
let ``fs_read reports missing files`` () : Task = task {
    let dir = mkTempDir ()
    let tools = ToolRegistry(DefaultTools.all ())
    let! result = tools.InvokeAsync("fs_read", Map.ofList [ "path", "missing.txt" ], ctx dir false false)
    Assert.True(result.IsError)
    Assert.Contains("File not found", result.Output)
}

[<Fact>]
let ``shell tool runs command when shell is allowed`` () : Task = task {
    if OperatingSystem.IsWindows() then
        return ()
    else
        let dir = mkTempDir ()
        let tools = ToolRegistry(DefaultTools.all ())
        let! result = tools.InvokeAsync("shell", Map.ofList [ "command", "echo hello-shell" ], ctx dir false true)
        Assert.False(result.IsError)
        Assert.Contains("hello-shell", result.Output)
        Assert.Contains("exit_code: 0", result.Output)
}

[<Fact>]
let ``git tool rejects unsupported commands`` () : Task = task {
    let dir = mkTempDir ()
    let tools = ToolRegistry(DefaultTools.all ())
    let! result = tools.InvokeAsync("git", Map.ofList [ "command", "push --force" ], ctx dir false false)
    Assert.True(result.IsError)
    Assert.Contains("Unsupported git command", result.Output)
}

[<Fact>]
let ``symlinks cannot be used to leave the workspace`` () : Task = task {
    if OperatingSystem.IsWindows() then
        return ()
    else
        let dir = mkTempDir ()
        let outside = mkTempDir ()
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "needle outside")
        File.WriteAllText(Path.Combine(dir, "inside.txt"), "needle inside")
        Directory.CreateSymbolicLink(Path.Combine(dir, "linkdir"), outside) |> ignore
        File.CreateSymbolicLink(Path.Combine(dir, "linkfile"), Path.Combine(outside, "secret.txt")) |> ignore
        File.CreateSymbolicLink(Path.Combine(dir, "dangling"), Path.Combine(outside, "new.txt")) |> ignore
        File.CreateSymbolicLink(Path.Combine(dir, "ok"), "inside.txt") |> ignore
        File.CreateSymbolicLink(Path.Combine(dir, "loop"), "loop") |> ignore
        let tools = ToolRegistry(DefaultTools.all ())
        for path in [ "linkdir/secret.txt"; "linkfile"; "loop" ] do
            let! result = tools.InvokeAsync("fs_read", Map.ofList [ "path", path ], ctx dir false false)
            Assert.True(result.IsError, path)
        for path in [ "dangling"; "linkdir/new.txt" ] do
            let! result = tools.InvokeAsync("fs_write", Map.ofList [ "path", path; "content", "x" ], ctx dir true false)
            Assert.True(result.IsError, path)
        Assert.False(File.Exists(Path.Combine(outside, "new.txt")))
        let! ok = tools.InvokeAsync("fs_read", Map.ofList [ "path", "ok" ], ctx dir false false)
        Assert.Equal("needle inside", ok.Output)
        let! search = tools.InvokeAsync("fs_search", Map.ofList [ "query", "needle" ], ctx dir false false)
        Assert.Contains("inside.txt", search.Output)
        Assert.DoesNotContain("outside", search.Output)
        // A workspace that is itself reached through a link still works.
        let alias = Path.Combine(mkTempDir (), "ws")
        Directory.CreateSymbolicLink(alias, dir) |> ignore
        let! viaAlias = tools.InvokeAsync("fs_read", Map.ofList [ "path", "inside.txt" ], ctx alias false false)
        Assert.False(viaAlias.IsError)
}

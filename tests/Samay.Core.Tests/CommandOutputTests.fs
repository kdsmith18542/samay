module Samay.Core.Tests.CommandOutputTests

open System
open System.Diagnostics
open System.IO
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Tools

let private newFolder () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-output-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    dir

let private run (tool: ITool) (dir: string) (command: string) : Task<ToolResult> =
    tool.ExecuteAsync(
        Map.ofList [ "command", command ],
        { ProjectId = "test"; WorkingDirectory = dir; AllowWrite = false; AllowShell = true; CancellationToken = CancellationToken.None })

let private git (dir: string) (arguments: string list) =
    let psi = ProcessStartInfo("git", WorkingDirectory = dir)
    for a in [ "-c"; "user.name=t"; "-c"; "user.email=t@example.com" ] @ arguments do psi.ArgumentList.Add a
    use proc = Process.Start psi
    proc.WaitForExit()
    Assert.Equal(0, proc.ExitCode)

let private manyScripts = "Größe база 数据库 🔒"
let private printFile = if OperatingSystem.IsWindows() then "type text.txt" else "cat text.txt"

[<Theory>]
[<InlineData("diff", "+Größe база 数据库 🔒")>]
[<InlineData("status", "größe-数据库.txt")>]
[<InlineData("log", "Größe база 数据库 🔒")>]
[<InlineData("branch", "größe-база")>]
[<InlineData("show", "größe-数据库.txt")>]
let ``git output keeps text in any script`` (command: string, expected: string) : Task = task {
    let dir = newFolder ()
    let file = Path.Combine(dir, "größe-数据库.txt")
    git dir [ "init"; "-q"; "-b"; "größe-база" ]
    git dir [ "config"; "core.autocrlf"; "false" ]
    File.WriteAllText(file, "one\n")
    git dir [ "add"; "." ]
    git dir [ "commit"; "-qm"; manyScripts ]
    File.AppendAllText(file, manyScripts + "\n")
    let! result = run (GitTool()) dir command
    Assert.False(result.IsError, result.Output)
    Assert.Contains(expected, result.Output)
}

[<Fact>]
let ``shell output in UTF-8 keeps text in any script`` () : Task = task {
    let dir = newFolder ()
    File.WriteAllText(Path.Combine(dir, "text.txt"), manyScripts + "\n")
    let! result = run (ShellTool()) dir printFile
    Assert.Contains(manyScripts, result.Output)
}

[<Fact>]
let ``shell output in the console's encoding keeps its accents`` () : Task = task {
    let! result = run (ShellTool()) (newFolder ()) "echo Größe"
    Assert.Contains("Größe", result.Output)
}

[<Fact>]
let ``each line of shell output is read in its own encoding`` () : Task = task {
    let dir = newFolder ()
    File.WriteAllText(Path.Combine(dir, "text.txt"), manyScripts + "\n")
    let! result = run (ShellTool()) dir (sprintf "echo Größe&& %s&& echo Größe" printFile)
    let lines = result.Output.ReplaceLineEndings("\n").Split('\n') |> List.ofArray
    Assert.Equal<string list>([ "exit_code: 0"; "stdout:"; "Größe"; manyScripts; "Größe" ], lines)
}

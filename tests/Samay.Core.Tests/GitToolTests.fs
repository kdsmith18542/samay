module Samay.Core.Tests.GitToolTests

open System
open System.Diagnostics
open System.IO
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Tools

/// Plain git, as a user would run it.
let private git (dir: string) (arguments: string list) =
    let psi = ProcessStartInfo("git", WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true)
    for a in [ "-c"; "user.name=t"; "-c"; "user.email=t@example.com"; "-c"; "protocol.file.allow=always" ] @ arguments do
        psi.ArgumentList.Add a
    use proc = Process.Start psi
    let errors = proc.StandardError.ReadToEndAsync()
    let output = proc.StandardOutput.ReadToEnd()
    proc.WaitForExit()
    errors.Wait()
    output

let private newRepository () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-git-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    git dir [ "init"; "-q"; "-b"; "main" ] |> ignore
    git dir [ "config"; "core.autocrlf"; "false" ] |> ignore
    File.WriteAllText(Path.Combine(dir, "a.txt"), "one\n")
    git dir [ "add"; "." ] |> ignore
    git dir [ "commit"; "-qm"; "first" ] |> ignore
    dir

let private runTool (dir: string) (command: string) : Task<ToolResult> =
    GitTool() :> ITool
    |> fun tool ->
        tool.ExecuteAsync(
            Map.ofList [ "command", command ],
            { ProjectId = "test"; WorkingDirectory = dir; AllowWrite = false; AllowShell = false; CancellationToken = CancellationToken.None })

let private commands = [ "status"; "diff"; "log"; "branch"; "show" ]
let private plainCommands = [ [ "status"; "--short" ]; [ "diff" ]; [ "log"; "--oneline" ]; [ "show"; "--stat"; "HEAD" ] ]

/// A shell command that leaves a file behind, in the form git settings use on every system.
let private leaves (marker: string) (rest: string) = sprintf "touch '%s'; %s" (marker.Replace('\\', '/')) rest

let private writeScript (path: string) (command: string) =
    Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
    File.WriteAllText(path, "#!/bin/sh\n" + command + "\n")
    if not (OperatingSystem.IsWindows()) then
        File.SetUnixFileMode(path, UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)

let private edit dir = File.AppendAllText(Path.Combine(dir, "a.txt"), "two\n")
let private touch dir = File.SetLastWriteTimeUtc(Path.Combine(dir, "a.txt"), DateTime.UtcNow.AddDays -1.0)
let private attributes dir (text: string) = File.WriteAllText(Path.Combine(dir, ".gitattributes"), text + "\n")

let private addSubmodule dir =
    git dir [ "submodule"; "--quiet"; "add"; newRepository (); "sub" ] |> ignore
    git dir [ "commit"; "-qm"; "submodule" ] |> ignore
    Path.Combine(dir, "sub")

/// Repositories whose own settings or files name a program.
let private repositories : Map<string, string -> string -> unit> =
    Map.ofList [
        "file watcher", fun dir marker ->
            git dir [ "config"; "core.fsmonitor"; leaves marker "exit 1 #" ] |> ignore
            edit dir
        "clean filter", fun dir marker ->
            git dir [ "config"; "filter.x.clean"; leaves marker "cat" ] |> ignore
            attributes dir "* filter=x"
            edit dir
        "filter name with other characters", fun dir marker ->
            git dir [ "config"; "filter.X=y.z.clean"; leaves marker "cat" ] |> ignore
            attributes dir "* filter=X=y.z"
            edit dir
        "required filter process", fun dir marker ->
            git dir [ "config"; "filter.x.process"; leaves marker "exit 1" ] |> ignore
            git dir [ "config"; "filter.x.required"; "true" ] |> ignore
            attributes dir "* filter=x"
            edit dir
        "included settings", fun dir marker ->
            git dir [ "config"; "--file"; Path.Combine(dir, ".git", "more"); "filter.x.clean"; leaves marker "cat" ] |> ignore
            git dir [ "config"; "include.path"; "more" ] |> ignore
            attributes dir "* filter=x"
            edit dir
        "worktree settings", fun dir marker ->
            git dir [ "config"; "extensions.worktreeConfig"; "true" ] |> ignore
            git dir [ "config"; "--worktree"; "filter.x.clean"; leaves marker "cat" ] |> ignore
            attributes dir "* filter=x"
            edit dir
        "external diff", fun dir marker ->
            git dir [ "config"; "diff.external"; leaves marker "true" ] |> ignore
            edit dir
        "diff driver", fun dir marker ->
            git dir [ "config"; "diff.x.command"; leaves marker "true" ] |> ignore
            attributes dir "* diff=x"
            edit dir
        "text conversion", fun dir marker ->
            git dir [ "config"; "diff.x.textconv"; leaves marker "cat" ] |> ignore
            attributes dir "* diff=x"
            edit dir
        "hook", fun dir marker ->
            writeScript (Path.Combine(dir, ".git", "hooks", "post-index-change")) (leaves marker "true")
            touch dir
        "hooks folder", fun dir marker ->
            git dir [ "config"; "core.hooksPath"; "own-hooks" ] |> ignore
            writeScript (Path.Combine(dir, "own-hooks", "post-index-change")) (leaves marker "true")
            touch dir
        "hook in settings", fun dir marker ->
            git dir [ "config"; "hook.x.command"; leaves marker "true" ] |> ignore
            git dir [ "config"; "hook.x.event"; "post-index-change" ] |> ignore
            touch dir
        "signature check", fun dir marker ->
            let script = Path.Combine(dir, ".git", "check")
            writeScript script (leaves marker "true")
            let commit = git dir [ "cat-file"; "commit"; "HEAD" ]
            let signed = commit.Replace("\n\n", "\ngpgsig -----BEGIN PGP SIGNATURE-----\n \n x\n -----END PGP SIGNATURE-----\n\n")
            let file = Path.Combine(dir, ".git", "signed")
            File.WriteAllText(file, signed)
            git dir [ "update-ref"; "HEAD"; (git dir [ "hash-object"; "-t"; "commit"; "-w"; file ]).Trim() ] |> ignore
            git dir [ "config"; "gpg.program"; script.Replace('\\', '/') ] |> ignore
            git dir [ "config"; "log.showSignature"; "true" ] |> ignore
            git dir [ "config"; "format.pretty"; "%h %G?" ] |> ignore
        "download of missing objects", fun dir marker ->
            edit dir
            git dir [ "config"; "core.repositoryFormatVersion"; "1" ] |> ignore
            git dir [ "config"; "extensions.partialClone"; "origin" ] |> ignore
            git dir [ "config"; "protocol.ext.allow"; "always" ] |> ignore
            let script = Path.Combine(dir, ".git", "remote")
            writeScript script (leaves marker "true")
            git dir [ "config"; "remote.origin.url"; "ext::" + script.Replace('\\', '/') ] |> ignore
            let blob = (git dir [ "rev-parse"; "HEAD:a.txt" ]).Trim()
            let file = Path.Combine(dir, ".git", "objects", blob.Substring(0, 2), blob.Substring 2)
            File.SetAttributes(file, FileAttributes.Normal)
            File.Delete file
        "submodule filter", fun dir marker ->
            let sub = addSubmodule dir
            git sub [ "config"; "filter.x.clean"; leaves marker "cat" ] |> ignore
            attributes sub "* filter=x"
            touch sub
        "submodule diff", fun dir marker ->
            let sub = addSubmodule dir
            git sub [ "config"; "diff.x.textconv"; leaves marker "cat" ] |> ignore
            attributes sub "* diff=x"
            edit sub
            git sub [ "commit"; "-qam"; "second" ] |> ignore
            git dir [ "config"; "diff.submodule"; "diff" ] |> ignore
    ]

// Settings that the oldest supported git versions don't have.
let private newerGitOnly = set [ "hook in settings" ]

let repositoryNames = repositories |> Map.toSeq |> Seq.map (fst >> Array.singleton<string> >> Array.map box)

[<Theory>]
[<MemberData(nameof repositoryNames)>]
let ``git inspection ignores repository-supplied programs`` (name: string) : Task = task {
    let build () =
        let dir = newRepository ()
        let marker = Path.Combine(Path.GetTempPath(), "samay-ran-" + Guid.NewGuid().ToString("N"))
        repositories[name] dir marker
        File.Delete marker
        dir, marker
    // On CI, also check that the repository would have an effect.
    if Environment.GetEnvironmentVariable "GITHUB_ACTIONS" = "true" && not (newerGitOnly.Contains name) then
        let dir, marker = build ()
        for arguments in plainCommands do git dir arguments |> ignore
        Assert.True(File.Exists marker, "the test repository has no effect on plain git")
    let dir, marker = build ()
    for command in commands do
        let! result = runTool dir command
        Assert.False(File.Exists marker, command)
        if name <> "download of missing objects" then Assert.False(result.IsError, result.Output)
}

[<Fact>]
let ``git inspection shows changes, history and the branch`` () : Task = task {
    let dir = newRepository ()
    edit dir
    File.WriteAllText(Path.Combine(dir, "new.txt"), "new\n")
    let! status = runTool dir "status"
    Assert.Equal("## main\n M a.txt\n?? new.txt", status.Output)
    let! diff = runTool dir "diff"
    Assert.Contains("+two", diff.Output)
    let! log = runTool dir "log"
    Assert.EndsWith(" first", log.Output)
    let! branch = runTool dir "branch"
    Assert.Equal("main", branch.Output)
    let! show = runTool dir "show"
    Assert.Contains("a.txt | 1 +", show.Output)
}

[<Fact>]
let ``git inspection shows a submodule at another commit`` () : Task = task {
    let dir = newRepository ()
    let sub = addSubmodule dir
    edit sub
    let! dirty = runTool dir "status"
    Assert.Equal("## main", dirty.Output)
    git sub [ "commit"; "-qam"; "second" ] |> ignore
    let! moved = runTool dir "status"
    Assert.Equal("## main\n M sub", moved.Output)
}

[<Fact>]
let ``git inspection reports a folder without a repository`` () : Task = task {
    let dir = Path.Combine(Path.GetTempPath(), "samay-nogit-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    let! result = runTool dir "status"
    Assert.True result.IsError
    Assert.Contains("not a git repository", result.Output)
}

namespace Samay.Tools

open System
open System.Diagnostics
open System.IO
open System.Threading.Tasks
open Samay.Core

/// Runs git without the programs that a repository names in its own settings or hooks folder, and only on its own files.
/// Programs from the user's own git settings, such as Git LFS, still run.
module private GitRunner =

    /// A reason not to run git, in words for the model.
    exception GitUnavailable of string

    /// The full path of git. Starting it by name alone could pick a file called git in the current folder.
    let private gitPath =
        lazy (
            let name = if OperatingSystem.IsWindows() then "git.exe" else "git"
            let isProgram (path: string) =
                File.Exists path
                && (OperatingSystem.IsWindows()
                    || File.GetUnixFileMode path
                       &&& (UnixFileMode.UserExecute ||| UnixFileMode.GroupExecute ||| UnixFileMode.OtherExecute)
                       <> UnixFileMode.None)
            (Environment.GetEnvironmentVariable "PATH" |> Option.ofObj |> Option.defaultValue "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            |> Seq.map (fun dir -> dir.Trim().Trim('"'))
            |> Seq.filter Path.IsPathFullyQualified
            |> Seq.map (fun dir -> Path.Combine(dir, name))
            |> Seq.tryFind isProgram)

    /// Settings for every command: no file watcher, no hooks, no signature check, and UTF-8 text without escape codes.
    let private fixedSettings = [
        "core.fsmonitor", "false"
        "core.hooksPath", "/dev/null"
        "log.showSignature", "false"
        "core.quotePath", "false"
        "i18n.logOutputEncoding", "UTF-8"
    ]

    /// Start git with extra settings that win over the repository's, and no network access.
    let private start (ctx: ToolContext) (workTree: string option) (settings: (string * string) list) (gitArgs: string list) = task {
        match gitPath.Value with
        | None -> return raise (GitUnavailable "git was not found on PATH")
        | Some path ->
            let psi = ProcessStartInfo(path)
            for a in [ "--no-pager"; "--no-optional-locks" ] @ gitArgs do psi.ArgumentList.Add a
            psi.WorkingDirectory <- ctx.WorkingDirectory
            psi.RedirectStandardOutput <- true
            psi.RedirectStandardError <- true
            psi.StandardOutputEncoding <- Text.UTF8Encoding false
            psi.StandardErrorEncoding <- Text.UTF8Encoding false
            psi.UseShellExecute <- false
            psi.Environment["GIT_NO_LAZY_FETCH"] <- "1"
            psi.Environment["GIT_ALLOW_PROTOCOL"] <- "none"
            psi.Environment["LANGUAGE"] <- "en"
            workTree |> Option.iter (fun path -> psi.Environment["GIT_WORK_TREE"] <- path)
            // Added after any settings that the environment already passes this way.
            let first =
                match Int32.TryParse(Environment.GetEnvironmentVariable "GIT_CONFIG_COUNT") with
                | true, n when n > 0 -> n
                | _ -> 0
            settings
            |> List.iteri (fun i (key, value) ->
                psi.Environment[sprintf "GIT_CONFIG_KEY_%d" (first + i)] <- key
                psi.Environment[sprintf "GIT_CONFIG_VALUE_%d" (first + i)] <- value)
            psi.Environment["GIT_CONFIG_COUNT"] <- string (first + settings.Length)
            use proc = Process.Start(psi)
            let outTask = proc.StandardOutput.ReadToEndAsync()
            let errTask = proc.StandardError.ReadToEndAsync()
            do! proc.WaitForExitAsync(ctx.CancellationToken)
            let! stdout = outTask
            let! stderr = errTask
            return proc.ExitCode, stdout, stderr
    }

    /// The setting that turns off a program named by the repository, with its value when the user has none.
    let private replacement (key: string) =
        let firstDot, lastDot = key.IndexOf '.', key.LastIndexOf '.'
        match key.Substring(0, max firstDot 0), key.Substring(lastDot + 1) with
        | "filter", "required" -> Some (key, "false")
        | "filter", ("clean" | "smudge" | "process")
        | "gpg", ("program" | "defaultkeycommand")
        | "merge", "driver"
        | "mailmap", "file"
        | "core", ("virtualfilesystem" | "attributesfile") -> Some (key, "")
        | "hook", _ when lastDot > firstDot -> Some (key.Substring(0, lastDot) + ".enabled", "false")
        | _ -> None

    let private isRepository scope = scope = "local" || scope = "worktree"

    /// Settings that put the user's own programs and files, or none, in place of those the repository names.
    let private overrides (entries: (string * string * string) list) =
        let userValues =
            entries
            |> List.filter (fun (scope, _, _) -> not (isRepository scope))
            |> List.map (fun (_, key, value) -> key, value)
            |> Map.ofList
        entries
        |> List.filter (fun (scope, _, _) -> isRepository scope)
        |> List.choose (fun (_, key, _) -> replacement key)
        |> List.distinct
        |> List.map (fun (key, none) ->
            key, (if key.StartsWith "hook." then none else Map.tryFind key userValues |> Option.defaultValue none))

    /// Read `git config --list --show-scope -z`: scope, NUL, key, newline, value, NUL.
    let private parseSettings (output: string) =
        output.Split('\000')
        |> Array.chunkBySize 2
        |> Array.choose (function
            | [| scope; entry |] ->
                match entry.IndexOf '\n' with
                | -1 -> Some (scope, entry, "true")
                | i -> Some (scope, entry.Substring(0, i), entry.Substring(i + 1))
            | _ -> None)
        |> List.ofArray

    /// The work tree that a git folder's own settings name, as git writes it for a submodule.
    let private workTreeSetting (ctx: ToolContext) (gitFolder: string) =
        [ "config.worktree"; "config" ]
        |> List.map (fun name -> Path.Combine(gitFolder, name))
        |> List.filter File.Exists
        |> List.tryPick (fun file ->
            match (start ctx None [] [ "config"; "--file"; file; "--get"; "core.worktree" ]).GetAwaiter().GetResult() with
            | 0, output, _ -> Some (output.TrimEnd('\r', '\n'))
            | _ -> None)

    let runGit (ctx: ToolContext) (needsFiles: bool) (gitArgs: string list) = task {
        let workTree =
            // A repository that the user's environment names isn't the folder's choice.
            if not (String.IsNullOrEmpty(Environment.GetEnvironmentVariable "GIT_DIR")) then None
            else
                match GitRepository.locate (workTreeSetting ctx) ctx.WorkingDirectory with
                | Error message -> raise (GitUnavailable message)
                | Ok None -> raise (GitUnavailable "This folder is not a git repository.")
                | Ok (Some repository) when repository.IsBare && needsFiles ->
                    raise (GitUnavailable "This git repository has no working files.")
                | Ok (Some repository) -> Some repository.WorkTree
        let! listed = start ctx workTree fixedSettings [ "config"; "--list"; "--show-scope"; "-z" ]
        match listed with
        | 0, output, _ ->
            let entries = parseSettings output
            if not (entries |> List.exists (fun (scope, key, _) -> scope = "command" && key = "core.hookspath")) then
                raise (GitUnavailable "git 2.31 or later is required")
            if entries |> List.exists (fun (scope, key, value) ->
                isRepository scope && key.StartsWith "extensions." && value.Contains '/') then
                raise (GitUnavailable "Git inspection is not available here: this repository keeps its data in another place.")
            return! start ctx workTree (fixedSettings @ overrides entries) gitArgs
        | failed -> return failed
    }

    /// What went wrong, in fixed words: git's own messages can quote lines of the files it reads.
    let describeError (exitCode: int) (stderr: string) =
        let mentions (words: string list) = words |> List.exists (fun w -> stderr.Contains(w, StringComparison.OrdinalIgnoreCase))
        if mentions [ "not a git repository" ] then "This folder is not a git repository."
        elif mentions [ "dubious ownership" ] then
            "Git refuses this folder because it belongs to another user. To allow it, add the folder to safe.directory in your git settings."
        elif mentions [ "does not have any commits yet"; "ambiguous argument 'HEAD'" ] then "This repository has no commits yet."
        elif mentions [ "lazy fetching disabled"; "promisor remote" ] then
            "Some objects of this partial clone are missing, and they are not downloaded here."
        else sprintf "Git failed with exit code %d. Run the command in a terminal to see the reason." exitCode

    /// The git arguments for a supported command.
    let arguments (command: string) : string list option =
        // Looking for changes inside a submodule would start git there with the submodule's own settings.
        let noPrograms = [ "--no-ext-diff"; "--no-textconv"; "--submodule=short" ]
        match command.Trim().ToLowerInvariant() with
        | "status" -> Some [ "status"; "--short"; "--branch"; "--ignore-submodules=dirty" ]
        | "diff" -> Some ("diff" :: "--ignore-submodules=dirty" :: noPrograms)
        | "log" -> Some [ "log"; "-n"; "20"; "--oneline" ]
        | "branch" -> Some [ "branch"; "--show-current" ]
        | "show" -> Some ("show" :: noPrograms @ [ "--stat"; "HEAD" ])
        | _ -> None

    let formatResult (command: string) (exitCode: int, stdout: string, stderr: string) : ToolResult =
        let combined =
            if exitCode = 0 then stdout
            else stdout + "\n" + describeError exitCode stderr
        let text = if combined.Length > 32000 then combined.Substring(0, 32000) + "\n...[truncated]" else combined
        let output =
            if String.IsNullOrWhiteSpace text then
                sprintf "git %s: (no output, exit code %d)" command exitCode
            else text.Trim('\r', '\n').TrimEnd()
        { Output = output; IsError = exitCode <> 0 }

/// Read-only git inspection tool (status, diff, log, branch, show).
type GitTool() =
    interface ITool with
        member _.Schema = {
            Name = "git"
            Description = "Inspect git state (read-only). Supported commands: status, diff, log, branch, show."
            Parameters = [
                { Name = "command"; Type = "string"; Description = "One of: status, diff, log, branch, show"; Required = true }
            ]
        }
        member _.ExecuteAsync(args, ctx) = task {
            match Map.tryFind "command" args with
            | None -> return { Output = "Missing required argument: command (status|diff|log|branch|show)"; IsError = true }
            | Some command ->
                match GitRunner.arguments command with
                | None ->
                    return { Output = sprintf "Unsupported git command '%s'. Supported: status, diff, log, branch, show." command; IsError = true }
                | Some gitArgs ->
                    try
                        let! result = GitRunner.runGit ctx (List.contains gitArgs.Head [ "status"; "diff" ]) gitArgs
                        return GitRunner.formatResult command result
                    with ex ->
                        let message =
                            match ex with
                            | GitRunner.GitUnavailable message -> message
                            | _ -> ex.Message
                        return { Output = sprintf "Failed to run git: %s" message; IsError = true }
        }

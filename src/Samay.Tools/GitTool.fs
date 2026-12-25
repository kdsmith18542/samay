namespace Samay.Tools

open System
open System.Diagnostics
open System.Threading.Tasks
open Samay.Core

module private GitRunner =
    let runGit (ctx: ToolContext) (gitArgs: string list) = task {
        let psi = ProcessStartInfo("git")
        for a in gitArgs do psi.ArgumentList.Add a
        psi.WorkingDirectory <- ctx.WorkingDirectory
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        use proc = Process.Start(psi)
        let outTask = proc.StandardOutput.ReadToEndAsync()
        let errTask = proc.StandardError.ReadToEndAsync()
        do! proc.WaitForExitAsync(ctx.CancellationToken)
        let! stdout = outTask
        let! stderr = errTask
        return proc.ExitCode, stdout, stderr
    }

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
                let gitArgs =
                    match command.Trim().ToLowerInvariant() with
                    | "status" -> Some [ "status"; "--short"; "--branch" ]
                    | "diff" -> Some [ "diff" ]
                    | "log" -> Some [ "log"; "-n"; "20"; "--oneline" ]
                    | "branch" -> Some [ "branch"; "--show-current" ]
                    | "show" -> Some [ "show"; "--stat"; "HEAD" ]
                    | _ -> None
                match gitArgs with
                | None ->
                    return { Output = sprintf "Unsupported git command '%s'. Supported: status, diff, log, branch, show." command; IsError = true }
                | Some gitArgs ->
                    try
                        let! (exitCode, stdout, stderr) = GitRunner.runGit ctx gitArgs
                        let combined =
                            if String.IsNullOrWhiteSpace stderr then stdout
                            else stdout + "\n" + stderr
                        let text = if combined.Length > 32000 then combined.Substring(0, 32000) + "\n...[truncated]" else combined
                        let output =
                            if String.IsNullOrWhiteSpace text then
                                sprintf "git %s: (no output, exit code %d)" command exitCode
                            else text.TrimEnd()
                        return { Output = output; IsError = exitCode <> 0 }
                    with ex ->
                        return { Output = sprintf "Failed to run git: %s" ex.Message; IsError = true }
        }

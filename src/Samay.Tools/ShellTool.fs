namespace Samay.Tools

open System
open System.Diagnostics
open System.Threading.Tasks
open Samay.Core

/// Run a shell command in the workspace. Disabled unless the tool context allows shell access.
type ShellTool() =
    interface ITool with
        member _.Schema = {
            Name = "shell"
            Description = "Run a shell command inside the project workspace. Only available when shell execution is enabled by policy."
            Parameters = [
                { Name = "command"; Type = "string"; Description = "Shell command to execute"; Required = true }
                { Name = "timeout_seconds"; Type = "integer"; Description = "Timeout in seconds (default 60, max 600)"; Required = false }
            ]
        }
        member _.ExecuteAsync(args, ctx) = task {
            if not ctx.AllowShell then
                return { Output = "Shell execution is disabled by policy (AllowShell=false)."; IsError = true }
            else
                match Map.tryFind "command" args with
                | None | Some "" -> return { Output = "Missing required argument: command"; IsError = true }
                | Some command ->
                    let timeoutSeconds =
                        match Map.tryFind "timeout_seconds" args with
                        | Some s ->
                            match Int32.TryParse(s.Trim()) with
                            | true, n when n > 0 -> min n 600
                            | _ -> 60
                        | None -> 60
                    try
                        let psi = ProcessStartInfo()
                        if OperatingSystem.IsWindows() then
                            psi.FileName <- "cmd.exe"
                            psi.ArgumentList.Add("/C")
                            psi.ArgumentList.Add(command)
                        else
                            psi.FileName <- "/bin/sh"
                            psi.ArgumentList.Add("-c")
                            psi.ArgumentList.Add(command)
                        psi.WorkingDirectory <- ctx.WorkingDirectory
                        psi.RedirectStandardOutput <- true
                        psi.RedirectStandardError <- true
                        psi.RedirectStandardInput <- true
                        psi.UseShellExecute <- false
                        use proc = Process.Start(psi)
                        let outTask = CommandOutput.readAsync proc.StandardOutput
                        let errTask = CommandOutput.readAsync proc.StandardError
                        let waitTask = proc.WaitForExitAsync(ctx.CancellationToken)
                        let! completed = Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromSeconds(float timeoutSeconds), ctx.CancellationToken))
                        let timedOut = not (Object.ReferenceEquals(completed, waitTask))
                        if timedOut then
                            try proc.Kill(true) with _ -> ()
                        let! stdout = outTask
                        let! stderr = errTask
                        let exitCode = if timedOut then -1 else proc.ExitCode
                        let sb = Text.StringBuilder()
                        if timedOut then sb.AppendLine(sprintf "Command timed out after %d seconds." timeoutSeconds) |> ignore
                        sb.AppendLine(sprintf "exit_code: %d" exitCode) |> ignore
                        if not (String.IsNullOrWhiteSpace stdout) then
                            sb.AppendLine("stdout:") |> ignore
                            sb.AppendLine(stdout) |> ignore
                        if not (String.IsNullOrWhiteSpace stderr) then
                            sb.AppendLine("stderr:") |> ignore
                            sb.AppendLine(stderr) |> ignore
                        let text = sb.ToString()
                        let text = if text.Length > 32000 then text.Substring(0, 32000) + "\n...[truncated]" else text
                        return { Output = text.TrimEnd(); IsError = timedOut || exitCode <> 0 }
                    with ex ->
                        return { Output = sprintf "Failed to run shell command: %s" ex.Message; IsError = true }
        }

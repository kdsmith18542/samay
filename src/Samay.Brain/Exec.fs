module Samay.Brain.Exec

open System
open System.Diagnostics
open System.Threading
open System.Threading.Tasks
open System.Text
open System.IO
open Samay.Brain.Types
open StatusUpdateNotifier

/// Represents the parameters for executing a command.
type ExecParams = {
    Command: string list
    Cwd: string option
    TimeoutMs: int option
}

/// Represents the output of an executed command.
type ExecOutput = {
    ExitCode: int
    Stdout: string
    Stderr: string
    DurationMs: int64
}

/// Security validation for commands
module private ExecSecurity =
    /// List of dangerous commands that should be blocked
    let private dangerousCommands = [
        "rm"; "rmdir"; "del"; "format"; "fdisk"; "mkfs"
        "shutdown"; "reboot"; "halt"; "poweroff"
        "sudo"; "su"; "chmod"; "chown"
        "wget"; "curl"; "nc"; "netcat"; "telnet"
    ]
    
    /// Validates if a command is safe to execute
    let validateCommand (command: string list) : Result<unit, string> =
        match command with
        | [] -> Error "Empty command not allowed"
        | cmd :: _ ->
            let cmdName = Path.GetFileNameWithoutExtension(cmd).ToLower()
            if dangerousCommands |> List.contains cmdName then
                Error $"Command '{cmdName}' is not allowed for security reasons"
            else
                Ok ()

/// Default timeout in milliseconds (30 seconds)
let private defaultTimeoutMs = 30000

/// Executes a command and captures its output with full process control.
let executeCommand (logger: ILogger) (execParams: ExecParams) : Async<Result<ExecOutput, string>> =
    async {
        try
            // Security validation
            match ExecSecurity.validateCommand execParams.Command with
            | Error securityError ->
                logger.Log($"Security validation failed: {securityError}")
                return Error securityError
            | Ok () ->
            
            let stopwatch = Stopwatch.StartNew()
            let timeoutMs = execParams.TimeoutMs |> Option.defaultValue defaultTimeoutMs
            
            match execParams.Command with
            | [] -> 
                return Error "No command specified"
            | command :: args ->
                
                let argsStr = String.Join(" ", args)
                logger.LogInformation($"Executing command: {command} {argsStr}")
                
                use proc = new Process()
                
                // Configure process start info
                proc.StartInfo.FileName <- command
                proc.StartInfo.Arguments <- String.Join(" ", args)
                proc.StartInfo.UseShellExecute <- false
                proc.StartInfo.RedirectStandardOutput <- true
                proc.StartInfo.RedirectStandardError <- true
                proc.StartInfo.CreateNoWindow <- true
                
                // Set working directory if specified
                match execParams.Cwd with
                | Some cwd when Directory.Exists(cwd) ->
                    proc.StartInfo.WorkingDirectory <- cwd
                    logger.LogInformation($"Working directory set to: {cwd}")
                | Some cwd ->
                    logger.Log($"Warning: Working directory does not exist: {cwd}")
                | None -> ()
                
                // StringBuilder for capturing output
                let stdoutBuilder = StringBuilder()
                let stderrBuilder = StringBuilder()
                
                // Event handlers for output capture
                proc.OutputDataReceived.Add(fun args ->
                    if not (isNull args.Data) then
                        stdoutBuilder.AppendLine(args.Data) |> ignore
                )
                
                proc.ErrorDataReceived.Add(fun args ->
                    if not (isNull args.Data) then
                        stderrBuilder.AppendLine(args.Data) |> ignore
                        
                        // Check for status updates and relay them
                        if args.Data.StartsWith("{\"eventType\":\"StatusUpdate\"") then
                            try
                                // Notify any registered status listener
                                match StatusUpdateNotifier.currentListener with
                                | Some listener -> listener args.Data
                                | None -> ()
                            with ex ->
                                logger.Log($"Error processing status update: {ex.Message}")
                )
                
                // Start the process
                let processStarted = proc.Start()
                if not processStarted then
                    return Error $"Failed to start process: {command}"
                else
                    
                    // Begin reading output asynchronously
                    proc.BeginOutputReadLine()
                    proc.BeginErrorReadLine()
                    
                    // Wait for process completion with timeout
                    let! processCompleted = 
                        async {
                            return proc.WaitForExit(timeoutMs)
                        }
                    
                    let exitCode = 
                        if processCompleted then
                            // Process completed within timeout
                            proc.WaitForExit() // Ensure all output is captured
                            proc.ExitCode
                        else
                            // Process timed out
                            logger.Log($"Process timed out after {timeoutMs}ms, killing process")
                            try
                                proc.Kill()
                                proc.WaitForExit(5000) |> ignore // Wait up to 5 seconds for cleanup
                            with
                            | ex -> logger.Log($"Error killing timed-out process: {ex.Message}")
                            -1 // Return -1 for timeout
                    
                    stopwatch.Stop()
                    
                    let stdout = stdoutBuilder.ToString().TrimEnd()
                    let stderr = stderrBuilder.ToString().TrimEnd()
                    
                    let result = {
                        ExitCode = exitCode
                        Stdout = stdout
                        Stderr = stderr
                        DurationMs = stopwatch.ElapsedMilliseconds
                    }
                    
                    logger.LogInformation($"Command completed: exit code {exitCode}, duration {stopwatch.ElapsedMilliseconds}ms")
                    
                    if exitCode = -1 then
                        return Error $"Command timed out after {timeoutMs}ms"
                    else
                        return Ok result
                    
        with
        | :? FileNotFoundException as ex ->
            logger.Log($"Command not found: {ex.Message}")
            return Error $"Command not found: {ex.FileName}"
        | :? UnauthorizedAccessException as ex ->
            logger.Log($"Access denied: {ex.Message}")
            return Error "Access denied: insufficient permissions to execute command"
        | ex ->
            logger.Log($"Unexpected error executing command: {ex.Message}")
            return Error $"Failed to execute command: {ex.Message}"
    }

/// Executes a simple command with default parameters
let executeSimpleCommand (logger: ILogger) (command: string) (args: string list) : Async<Result<ExecOutput, string>> =
    let execParams = {
        Command = command :: args
        Cwd = None
        TimeoutMs = None
    }
    executeCommand logger execParams

/// Executes a command in a specific working directory
let executeCommandInDirectory (logger: ILogger) (workingDir: string) (command: string) (args: string list) : Async<Result<ExecOutput, string>> =
    let execParams = {
        Command = command :: args
        Cwd = Some workingDir
        TimeoutMs = None
    }
    executeCommand logger execParams

/// Executes a command with a custom timeout
let executeCommandWithTimeout (logger: ILogger) (timeoutMs: int) (command: string) (args: string list) : Async<Result<ExecOutput, string>> =
    let execParams = {
        Command = command :: args
        Cwd = None
        TimeoutMs = Some timeoutMs
    }
    executeCommand logger execParams
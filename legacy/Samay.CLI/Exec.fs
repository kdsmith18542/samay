namespace Samay.CLI

open System
open System.IO
open System.Diagnostics
open System.Threading.Tasks
open Argu
open Samay.Brain
open Samay.Brain.Types

/// Configuration options for the exec command
[<CLIMutable>]
type ExecConfig = {
    Images: string list
    Model: string option
    ConfigProfile: string option
    FullAuto: bool
    BypassApprovalsAndSandbox: bool
    WorkingDirectory: string option
    SkipGitRepoCheck: bool
    ColorMode: ColorMode
    LastMessageFile: string option
    Prompt: string option
}

/// Color output mode for the exec command
and ColorMode =
    | Always
    | Never
    | Auto

/// CLI arguments for the exec command
type ExecArgs =
    | [<AltCommandLine("--exec-images")>] Images of string
    | [<AltCommandLine("--exec-model")>] Model of string
    | [<AltCommandLine("--exec-profile")>] Profile of string
    | [<AltCommandLine("--exec-full-auto")>] Full_Auto
    | [<AltCommandLine("--dangerously-bypass-approvals-and-sandbox")>] Bypass_Approvals_And_Sandbox
    | [<AltCommandLine("--cwd")>] Working_Directory of string
    | [<AltCommandLine("--exec-skip-git-check")>] Skip_Git_Repo_Check
    | [<AltCommandLine("--exec-color")>] Color of string
    | [<AltCommandLine("--exec-last-message-file")>] Last_Message_File of string
    | [<MainCommand; Last>] Prompt of string

    interface IArgParserTemplate with
        member s.Usage =
            match s with
            | Images _ -> "Container images to use for execution"
            | Model _ -> "Model to use for execution"
            | Profile _ -> "Configuration profile to use"
            | Full_Auto -> "Run in full auto mode (no approvals needed)"
            | Bypass_Approvals_And_Sandbox -> "DANGER: Bypass all approvals and sandboxing"
            | Working_Directory _ -> "Working directory for execution"
            | Skip_Git_Repo_Check -> "Skip git repository check"
            | Color _ -> "Color output (always|never|auto)"
            | Last_Message_File _ -> "File to write the last message to"
            | Prompt _ -> "The prompt to execute"

module Exec =
    /// Parse color mode from string
    let parseColorMode (s: string) =
        match s.ToLowerInvariant() with
        | "always" -> Always
        | "never" -> Never
        | "auto" -> Auto
        | _ -> Auto

    /// Get default configuration
    let getDefaultConfig() = {
        Images = []
        Model = None
        ConfigProfile = None
        FullAuto = false
        BypassApprovalsAndSandbox = false
        WorkingDirectory = None
        SkipGitRepoCheck = false
        ColorMode = Auto
        LastMessageFile = None
        Prompt = None
    }

    /// Parse command line arguments into configuration
    let parseArgs (args: string list) =
        let parser = ArgumentParser.Create<ExecArgs>(programName = "samay exec")
        let results = parser.ParseCommandLine(args |> List.toArray, raiseOnUsage = false)
        
        let mutable config = getDefaultConfig()
        
        // Process each argument
        for arg in results.GetAllResults() do
            match arg with
            | Images img -> config <- { config with Images = img :: config.Images }
            | Model m -> config <- { config with Model = Some m }
            | Profile p -> config <- { config with ConfigProfile = Some p }
            | Full_Auto -> config <- { config with FullAuto = true }
            | Bypass_Approvals_And_Sandbox -> config <- { config with BypassApprovalsAndSandbox = true }
            | Working_Directory dir -> config <- { config with WorkingDirectory = Some dir }
            | Skip_Git_Repo_Check -> config <- { config with SkipGitRepoCheck = true }
            | Color mode -> config <- { config with ColorMode = parseColorMode mode }
            | Last_Message_File path -> config <- { config with LastMessageFile = Some path }
            | Prompt p -> config <- { config with Prompt = Some p }
        
        // Handle prompt from stdin if not provided as argument
        if config.Prompt.IsNone && not Console.IsInputRedirected then
            Console.Error.WriteLine("No prompt provided. Either specify one as an argument or pipe the prompt into stdin.")
            Environment.Exit(1)
        
        config

    /// Check if running in a git repository
    let isGitRepo (dir: string) =
        try
            let startInfo = ProcessStartInfo(
                FileName = "git",
                Arguments = "rev-parse --is-inside-work-tree",
                WorkingDirectory = dir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            )
            
            use proc = new Process()
            proc.StartInfo <- startInfo
            proc.Start() |> ignore
            proc.WaitForExit()
            
            proc.ExitCode = 0
        with _ -> false

    /// Execute the exec command
    let execute (config: ExecConfig) = task {
        try
            // Set working directory
            let workingDir = 
                config.WorkingDirectory 
                |> Option.defaultWith (fun () -> Directory.GetCurrentDirectory())
            
            // Check if in git repo if required
            if not config.SkipGitRepoCheck && not (isGitRepo workingDir) then
                Console.Error.WriteLine("Error: Not in a git repository. Use --skip-git-repo-check to override.")
                return 1
            else
                // Implement actual command execution
                let prompt = config.Prompt |> Option.defaultValue ""
                
                // For now, provide a simple implementation that shows the configuration
                // and indicates that the prompt would be processed
                printfn "=== Samay CLI Exec Command ==="
                printfn "Working Directory: %s" workingDir
                printfn "Model: %s" (config.Model |> Option.defaultValue "default")
                printfn "Full Auto: %b" config.FullAuto
                printfn "Bypass Approvals: %b" config.BypassApprovalsAndSandbox
                printfn "Color Mode: %A" config.ColorMode
                
                if not (String.IsNullOrWhiteSpace(prompt)) then
                    printfn ""
                    printfn "=== Prompt to Execute ==="
                    printfn "%s" prompt
                    printfn ""
                    printfn "Note: Full brain integration requires the Samay.Brain project."
                    printfn "This is a simplified CLI implementation."
                else
                    printfn ""
                    printfn "No prompt provided. Use --help for usage information."
                
                return 0
                
        with ex ->
            Console.Error.WriteLine($"Error: {ex.Message}")
            return 1
    }

    /// Main entry point for the exec command
    let main (args: string list) = task {
        let config = parseArgs args
        return! execute config
    }

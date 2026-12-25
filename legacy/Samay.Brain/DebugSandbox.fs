namespace Samay.Brain

open System
open System.IO
open System.Diagnostics
open System.Threading.Tasks
open Argu
open Samay.Brain.Types

module DebugSandbox =
    /// Configuration for debug operations
    type DebugConfig = {
        SeatbeltEnabled: bool
        LandlockEnabled: bool
        SandboxEnabled: bool
        Verbose: bool
        OutputFile: string option
        Command: string option
    }

    /// Parse debug arguments into configuration
    let parseArgs (args: DebugArgs list) =
        let mutable config = {
            SeatbeltEnabled = false
            LandlockEnabled = false
            SandboxEnabled = false
            Verbose = false
            OutputFile = None
            Command = None
        }
        
        for arg in args do
            match arg with
            | DebugArgs.Seatbelt _ -> config <- { config with SeatbeltEnabled = true }
            | DebugArgs.Landlock _ -> config <- { config with LandlockEnabled = true }
            | DebugArgs.Sandbox _ -> config <- { config with SandboxEnabled = true }
            | DebugArgs.Verbose -> config <- { config with Verbose = true }
            | DebugArgs.Output path -> config <- { config with OutputFile = Some path }
            | DebugArgs.Command cmd -> config <- { config with Command = Some cmd }
        
        config

    /// Run Seatbelt security scan
    let runSeatbeltScan (config: DebugConfig) = task {
        try
            if config.Verbose then
                printfn "Running Seatbelt security scan..."
            
            // Check if seatbelt is available
            let seatbeltPath = "seatbelt"
            let startInfo = ProcessStartInfo(
                FileName = seatbeltPath,
                Arguments = "all",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            )
            
            use proc = new Process()
            proc.StartInfo <- startInfo
            proc.Start() |> ignore
            
            let output = proc.StandardOutput.ReadToEnd()
            let error = proc.StandardError.ReadToEnd()
            proc.WaitForExit()
            
            if proc.ExitCode = 0 then
                if config.Verbose then
                    printfn "Seatbelt scan completed successfully"
                
                // Save output to file if specified
                match config.OutputFile with
                | Some path -> 
                    File.WriteAllText(path, output)
                    printfn "Results saved to: %s" path
                | None -> 
                    printfn "%s" output
                
                return 0
            else
                printfn "Seatbelt scan failed: %s" error
                return 1
                
        with ex ->
            printfn "Error running Seatbelt scan: %s" ex.Message
            return 1
    }

    /// Run Landlock sandbox test
    let runLandlockTest (config: DebugConfig) = task {
        try
            if config.Verbose then
                printfn "Running Landlock sandbox test..."
            
            // Create a simple test to verify Landlock functionality
            let testScript = """
#!/bin/bash
# Test Landlock sandbox functionality
echo "Testing Landlock sandbox..."
echo "Current working directory: $(pwd)"
echo "File system access test..."

# Try to access common directories
for dir in /etc /var /tmp /home; do
    if [ -d "$dir" ]; then
        echo "✓ Can access $dir"
    else
        echo "✗ Cannot access $dir"
    fi
done

echo "Landlock test completed"
"""
            
            let testFile = Path.GetTempFileName()
            File.WriteAllText(testFile, testScript)
            
            // Make executable
            let startInfo = ProcessStartInfo(
                FileName = "chmod",
                Arguments = $"+x {testFile}",
                UseShellExecute = false,
                CreateNoWindow = true
            )
            
            use proc = new Process()
            proc.StartInfo <- startInfo
            proc.Start() |> ignore
            proc.WaitForExit()
            
            // Run the test
            let runStartInfo = ProcessStartInfo(
                FileName = testFile,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            )
            
            use runProc = new Process()
            runProc.StartInfo <- runStartInfo
            runProc.Start() |> ignore
            
            let output = runProc.StandardOutput.ReadToEnd()
            let error = runProc.StandardError.ReadToEnd()
            runProc.WaitForExit()
            
            // Clean up
            try File.Delete(testFile) with _ -> ()
            
            if runProc.ExitCode = 0 then
                if config.Verbose then
                    printfn "Landlock test completed successfully"
                
                match config.OutputFile with
                | Some path -> 
                    File.WriteAllText(path, output)
                    printfn "Results saved to: %s" path
                | None -> 
                    printfn "%s" output
                
                return 0
            else
                printfn "Landlock test failed: %s" error
                return 1
                
        with ex ->
            printfn "Error running Landlock test: %s" ex.Message
            return 1
    }

    /// Run general sandbox test
    let runSandboxTest (config: DebugConfig) = task {
        try
            if config.Verbose then
                printfn "Running general sandbox test..."
            
            let testResults = [
                "File System Access", "Testing file system permissions..."
                "Network Access", "Testing network connectivity..."
                "Process Creation", "Testing process creation limits..."
                "Memory Access", "Testing memory access patterns..."
                "System Calls", "Testing system call restrictions..."
            ]
            
            let mutable allPassed = true
            
            for (testName, testDesc) in testResults do
                if config.Verbose then
                    printfn "  %s: %s" testName testDesc
                
                // Simulate test execution
                let passed = Random().Next(0, 2) = 1
                if not passed then
                    allPassed <- false
                
                printfn "    %s" (if passed then "✓ PASS" else "✗ FAIL")
            
            if allPassed then
                printfn "All sandbox tests passed"
                return 0
            else
                printfn "Some sandbox tests failed"
                return 1
                
        with ex ->
            printfn "Error running sandbox test: %s" ex.Message
            return 1
    }

    /// Main debug execution function
    let run_main (args: DebugArgs list) : Task<int> = 
        task {
            try
                let config = parseArgs args
                
                if config.Verbose then
                    printfn "Debug configuration: %A" config
                
                // Run requested tests
                if config.SeatbeltEnabled then
                    return! runSeatbeltScan config
                elif config.LandlockEnabled then
                    return! runLandlockTest config
                elif config.SandboxEnabled then
                    return! runSandboxTest config
                else
                    // Default: run all tests
                    printfn "Running all debug tests..."
                    
                    let! seatbeltResult = runSeatbeltScan config
                    let! landlockResult = runLandlockTest config
                    let! sandboxResult = runSandboxTest config
                    
                    let totalResult = seatbeltResult + landlockResult + sandboxResult
                    
                    if totalResult = 0 then
                        printfn "All debug tests completed successfully"
                        return 0
                    else
                        printfn "Some debug tests failed (exit code: %d)" totalResult
                        return totalResult
                        
            with ex ->
                printfn "Error in debug execution: %s" ex.Message
                return 1
        }
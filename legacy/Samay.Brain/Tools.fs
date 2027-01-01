namespace Samay.Brain

open System.Diagnostics

module Tools =

    let private runProcess (command: string) (args: string) = async {
        let processStartInfo = 
            ProcessStartInfo(FileName = command, Arguments = args, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true)
        use process = new Process(StartInfo = processStartInfo)
        process.Start() |> ignore
        let! output = process.StandardOutput.ReadToEndAsync()
        do! process.WaitForExitAsync()
        return output.Trim()
    }

    module Git =
        let createAndSwitchToBranch (branchName: string) = runProcess "git" $"checkout -b {branchName}"
        let addFile (filePath: string) = runProcess "git" $"add \"{filePath}\"

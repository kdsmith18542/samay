module Samay.Brain.GitIntegration

open System
open System.Diagnostics
open System.IO
open Samay.Brain.Types
open Samay.Brain.Config

/// Execute a git command and return the output
let private executeGitCommand (workingDir: string) (arguments: string list) =
    try
        let startInfo = new ProcessStartInfo()
        do startInfo.FileName <- "git"
        do startInfo.Arguments <- String.concat " " arguments
        do startInfo.WorkingDirectory <- workingDir
        do startInfo.RedirectStandardOutput <- true
        do startInfo.RedirectStandardError <- true
        do startInfo.UseShellExecute <- false
        do startInfo.CreateNoWindow <- true
        use proc = new Process()
        do proc.StartInfo <- startInfo
        do proc.Start() |> ignore
        do proc.WaitForExit()
        if proc.ExitCode = 0 then
            Ok (proc.StandardOutput.ReadToEnd().Trim())
        else
            Error (proc.StandardError.ReadToEnd())
    with
    | ex -> Error (sprintf "Git command failed: %s" ex.Message)

/// Check if current directory is a git repository
let isGitRepository (workingDir: string) =
    executeGitCommand workingDir ["rev-parse"; "--is-inside-work-tree"]
    |> Result.isOk

/// Get the current branch name
let getCurrentBranch (workingDir: string) =
    executeGitCommand workingDir ["rev-parse"; "--abbrev-ref"; "HEAD"]

/// Find merge commits related to an issue
let findMergeCommitsForIssue (workingDir: string) (issueId: string) =
    let commitPattern = sprintf "#%s|issue.*%s|fix.*%s" issueId issueId issueId
    executeGitCommand workingDir [
        "log"; 
        "--merges"; 
        "--grep"; commitPattern; 
        "--oneline"; 
        "-10"
    ]

/// Get the diff between two commits
let getCommitDiff (workingDir: string) (fromCommit: string) (toCommit: string) =
    executeGitCommand workingDir ["diff"; fromCommit; toCommit; "--unified=3"]

/// Get the content of a file at a specific commit
let getFileAtCommit (workingDir: string) (commit: string) (filePath: string) =
    executeGitCommand workingDir ["show"; sprintf "%s:%s" commit filePath]

/// Get the list of files changed in a commit
let getChangedFiles (workingDir: string) (commit: string) =
    executeGitCommand workingDir ["show"; "--name-only"; "--pretty=format:"; commit]

/// Find the most recent merge commit that might contain the final solution
let findFinalMergeCommit (workingDir: string) (issueId: string) =
    match findMergeCommitsForIssue workingDir issueId with
    | Ok commits ->
        let commitLines = commits.Split('\n') |> Array.filter (fun s -> s.Trim() <> "")
        if commitLines.Length > 0 then
            let latestCommit = commitLines.[0].Split(' ').[0]
            Ok latestCommit
        else
            Error "No merge commits found for this issue"
    | Error msg -> Error msg

/// Get the final code from the merge commit
let getFinalCodeFromGit (workingDir: string) (issueId: string) =
    try
        if not (isGitRepository workingDir) then
            Error "Not in a git repository"
        else
            match findFinalMergeCommit workingDir issueId with
            | Ok mergeCommit ->
                match getChangedFiles workingDir mergeCommit with
                | Ok files ->
                    let fileList = files.Split('\n') |> Array.filter (fun s -> s.Trim() <> "")
                    if fileList.Length > 0 then
                        // Get the content of the first changed file
                        let firstFile = fileList.[0]
                        match getFileAtCommit workingDir mergeCommit firstFile with
                        | Ok content -> Ok content
                        | Error msg -> Error $"Failed to get file content: {msg}"
                    else
                        Error "No files changed in merge commit"
                | Error msg -> Error $"Failed to get changed files: {msg}"
            | Error msg -> Error msg
    with
    | ex -> Error $"Git integration failed: {ex.Message}"

/// Get the diff between the merge commit and its parent
let getMergeDiff (workingDir: string) (issueId: string) =
    match findFinalMergeCommit workingDir issueId with
    | Ok mergeCommit ->
        executeGitCommand workingDir ["diff"; sprintf "%s^" mergeCommit; mergeCommit; "--unified=3"]
    | Error msg -> Error msg

/// Analyze the git history to extract the complete solution story
let analyzeSolutionHistory (workingDir: string) (issueId: string) =
    try
        if not (isGitRepository workingDir) then
            Error "Not in a git repository"
        else
            match findFinalMergeCommit workingDir issueId with
            | Ok mergeCommit ->
                // Get the commit message
                let commitMessage = executeGitCommand workingDir ["log"; "-1"; "--pretty=format:%B"; mergeCommit]
                
                // Get the diff
                let diff = getMergeDiff workingDir issueId
                
                // Get the final code
                let finalCode = getFinalCodeFromGit workingDir issueId
                
                match commitMessage, diff, finalCode with
                | Ok msg, Ok d, Ok code ->
                    Ok {
                        MergeCommit = mergeCommit
                        CommitMessage = msg
                        Diff = d
                        FinalCode = code
                        Timestamp = DateTimeOffset.Now
                    }
                | Error msg, _, _ -> Error $"Failed to get commit message: {msg}"
                | _, Error msg, _ -> Error $"Failed to get diff: {msg}"
                | _, _, Error msg -> Error $"Failed to get final code: {msg}"
            | Error msg -> Error msg
    with
    | ex -> Error $"Solution history analysis failed: {ex.Message}"

/// Get working directory (defaults to current directory)
let getWorkingDirectory () =
    Directory.GetCurrentDirectory()

/// Main function to get final code from Git (public interface)
let getFinalCodeFromGitForIssue (issueId: string) =
    let workingDir = getWorkingDirectory()
    getFinalCodeFromGit workingDir issueId 
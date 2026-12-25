module Samay.Brain.GitIntegration

open System
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions
open Samay.Brain.Types
open Samay.Brain.Config

/// Git commit information
type GitCommit = {
    Hash: string
    Author: string
    Date: DateTime
    Message: string
    Files: string list
}

/// Git branch information
type GitBranch = {
    Name: string
    IsCurrent: bool
    LastCommit: string
    LastCommitDate: DateTime
}

/// Git file status
type GitFileStatus = {
    FilePath: string
    Status: string // "modified", "added", "deleted", "renamed"
    Changes: int option // number of lines changed
}

/// Git repository information
type GitRepository = {
    WorkingDirectory: string
    RemoteUrl: string option
    CurrentBranch: string
    IsClean: bool
    LastCommit: GitCommit option
}

/// Git issue information
type GitIssueInfo = {
    Repository: GitRepository
    RelatedCommits: string list
    MergeCommits: string list
    FileChanges: string list
    SolutionCode: string option
}

/// Execute a git command and return the output
let executeGitCommand (workingDir: string) (arguments: string list) =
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

/// Execute a git command and return both stdout and stderr
let private executeGitCommandWithErrors (workingDir: string) (arguments: string list) =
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
        let stdout = proc.StandardOutput.ReadToEnd().Trim()
        let stderr = proc.StandardError.ReadToEnd().Trim()
        Ok (stdout, stderr, proc.ExitCode)
    with
    | ex -> Error (sprintf "Git command failed: %s" ex.Message)

/// Check if current directory is a git repository
let isGitRepository (workingDir: string) =
    executeGitCommand workingDir ["rev-parse"; "--is-inside-work-tree"]
    |> Result.isOk

/// Get the current branch name
let getCurrentBranch (workingDir: string) =
    executeGitCommand workingDir ["rev-parse"; "--abbrev-ref"; "HEAD"]

/// Get the list of files changed in a commit
let getChangedFiles (workingDir: string) (commit: string) =
    executeGitCommand workingDir ["show"; "--name-only"; "--pretty=format:"; commit]
    |> Result.map (fun output -> 
        output.Split('\n') 
        |> Array.filter (fun s -> s.Trim() <> "") 
        |> List.ofArray
    )

/// Get the last commit information
let getLastCommit (workingDir: string) : Result<GitCommit, string> =
    try
        let format = "%H%n%an%n%ai%n%s%n%b"
        let result = executeGitCommand workingDir ["log"; "-1"; sprintf "--pretty=format:%s" format]
        match result with
        | Ok output ->
            let lines = output.Split('\n')
            if lines.Length >= 4 then
                let hash = lines.[0]
                let author = lines.[1]
                let dateStr = lines.[2]
                let message = lines.[3]
                let files = getChangedFiles workingDir hash |> Result.defaultValue []
                let date = DateTime.Parse(dateStr)
                Ok {
                    Hash = hash
                    Author = author
                    Date = date
                    Message = message
                    Files = files
                }
            else
                Error "Invalid commit format"
        | Error msg -> Error msg
    with
    | ex -> Error (sprintf "Failed to get last commit: %s" ex.Message)

/// Get repository information
let getRepositoryInfo (workingDir: string) : Result<GitRepository, string> =
    try
        if not (isGitRepository workingDir) then
            Error "Not a git repository"
        else
            let currentBranch = getCurrentBranch workingDir
            let remoteUrl = executeGitCommand workingDir ["config"; "--get"; "remote.origin.url"]
            let isClean = executeGitCommand workingDir ["status"; "--porcelain"] |> Result.map (fun s -> s = "")
            let lastCommit = getLastCommit workingDir
            
            match currentBranch, isClean with
            | Ok branch, Ok clean ->
                Ok {
                    WorkingDirectory = workingDir
                    RemoteUrl = remoteUrl |> Result.toOption
                    CurrentBranch = branch
                    IsClean = clean
                    LastCommit = lastCommit |> Result.toOption
                }
            | Error msg, _ -> Error msg
            | _, Error msg -> Error msg
    with
    | ex -> Error (sprintf "Failed to get repository info: %s" ex.Message)

/// Get all branches
let getBranches (workingDir: string) : Result<GitBranch list, string> =
    try
        let result = executeGitCommand workingDir ["branch"; "-a"; "--format=%(refname:short)%n%(objectname)%n%(committerdate:iso)"]
        match result with
        | Ok output ->
            let lines = output.Split('\n')
            let branches = ResizeArray<GitBranch>()
            let currentBranch = getCurrentBranch workingDir |> Result.defaultValue ""
            
            let mutable date = DateTime.MinValue
            for i in 0..3..(lines.Length - 3) do
                if i + 2 < lines.Length then
                    let name = lines.[i]
                    let commit = lines.[i + 1]
                    let dateStr = lines.[i + 2]
                    if DateTime.TryParse(dateStr, &date) then
                        branches.Add({
                            Name = name
                            IsCurrent = name = currentBranch
                            LastCommit = commit
                            LastCommitDate = date
                        })
            Ok (List.ofSeq branches)
        | Error msg -> Error msg
    with
    | ex -> Error (sprintf "Failed to get branches: %s" ex.Message)

/// Get working directory status
let getWorkingDirectoryStatus (workingDir: string) : Result<GitFileStatus list, string> =
    try
        let result = executeGitCommand workingDir ["status"; "--porcelain"]
        match result with
        | Ok output ->
            let lines = output.Split('\n') |> Array.filter (fun s -> s.Trim() <> "")
            let statuses = ResizeArray<GitFileStatus>()
            
            for line in lines do
                if line.Length >= 3 then
                    let statusCode = line.Substring(0, 2)
                    let filePath = line.Substring(3)
                    
                    let status = 
                        match statusCode with
                        | "M " -> "modified"
                        | "A " -> "added"
                        | "D " -> "deleted"
                        | "R " -> "renamed"
                        | "C " -> "copied"
                        | "U " -> "unmerged"
                        | "??" -> "untracked"
                        | _ -> "unknown"
                    
                    statuses.Add({
                        FilePath = filePath
                        Status = status
                        Changes = None // Would need additional git command to get line counts
                    })
            
            Ok (List.ofSeq statuses)
        | Error msg -> Error msg
    with
    | ex -> Error (sprintf "Failed to get working directory status: %s" ex.Message)

/// Find merge commits related to an issue
let findMergeCommitsForIssue (workingDir: string) (issueId: string) =
    let commitPattern = sprintf "#%s|issue.*%s|fix.*%s|close.*%s|resolve.*%s" issueId issueId issueId issueId issueId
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

/// Get detailed commit information
let getCommitInfo (workingDir: string) (commitHash: string) : Result<GitCommit, string> =
    try
        let format = "%H%n%an%n%ai%n%s%n%b"
        let result = executeGitCommand workingDir ["log"; "-1"; commitHash; sprintf "--pretty=format:%s" format]
        match result with
        | Ok output ->
            let lines = output.Split('\n')
            if lines.Length >= 4 then
                let hash = lines.[0]
                let author = lines.[1]
                let dateStr = lines.[2]
                let message = lines.[3]
                let files = getChangedFiles workingDir commitHash |> Result.defaultValue []
                
                let date = DateTime.Parse(dateStr)
                
                Ok {
                    Hash = hash
                    Author = author
                    Date = date
                    Message = message
                    Files = files
                }
            else
                Error "Invalid commit format"
        | Error msg -> Error msg
    with
    | ex -> Error (sprintf "Failed to get commit info: %s" ex.Message)

/// Find commits by pattern (issue number, keyword, etc.)
let findCommitsByPattern (workingDir: string) (pattern: string) (maxResults: int) =
    executeGitCommand workingDir [
        "log"; 
        "--grep"; pattern; 
        "--oneline"; 
        sprintf "-%d" maxResults
    ]

/// Get commit history for a specific file
let getFileHistory (workingDir: string) (filePath: string) (maxResults: int) =
    executeGitCommand workingDir [
        "log"; 
        "--follow"; 
        "--oneline"; 
        sprintf "-%d" maxResults; 
        "--"; 
        filePath
    ]

/// Get blame information for a file
let getFileBlame (workingDir: string) (filePath: string) =
    executeGitCommand workingDir ["blame"; "--line-porcelain"; filePath]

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
                    let fileList = files |> List.filter (fun s -> s.Trim() <> "")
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

/// Enhanced function to get comprehensive Git information for an issue
let getIssueGitInfo (issueId: string) : Result<GitIssueInfo, string> =
    try
        let workingDir = getWorkingDirectory()
        
        if not (isGitRepository workingDir) then
            Error "Not in a git repository"
        else
            let repoInfo = getRepositoryInfo workingDir
            let relatedCommits = findCommitsByPattern workingDir issueId 20 |> Result.map (fun s -> s.Split('\n') |> List.ofArray)
            let mergeCommits = findMergeCommitsForIssue workingDir issueId |> Result.map (fun s -> s.Split('\n') |> List.ofArray)
            let solutionCode = getFinalCodeFromGit workingDir issueId |> Result.toOption
            
            // Get file changes from the most recent merge commit
            let fileChanges = 
                match findFinalMergeCommit workingDir issueId with
                | Ok mergeCommit -> getChangedFiles workingDir mergeCommit |> Result.defaultValue []
                | Error _ -> []
            
            match repoInfo, relatedCommits, mergeCommits with
            | Ok repo, Ok commits, Ok merges ->
                Ok {
                    Repository = repo
                    RelatedCommits = commits
                    MergeCommits = merges
                    FileChanges = fileChanges
                    SolutionCode = solutionCode
                }
            | Error msg, _, _ -> Error msg
            | _, Error msg, _ -> Error msg
            | _, _, Error msg -> Error msg
    with
    | ex -> Error $"Failed to get Git info for issue: {ex.Message}"

/// Create a new branch for an issue
let createIssueBranch (workingDir: string) (issueId: string) (branchName: string option) =
    try
        let branch = branchName |> Option.defaultValue $"issue-{issueId}"
        let result = executeGitCommand workingDir ["checkout"; "-b"; branch]
        match result with
        | Ok _ -> Ok branch
        | Error msg -> Error $"Failed to create branch: {msg}"
    with
    | ex -> Error $"Failed to create branch: {ex.Message}"

/// Stage and commit changes for an issue
let commitIssueChanges (workingDir: string) (issueId: string) (message: string) (files: string list) =
    try
        // Stage specific files or all changes
        let stageResult = 
            if files.IsEmpty then
                executeGitCommand workingDir ["add"; "."]
            else
                executeGitCommand workingDir (["add"] @ files)
        
        match stageResult with
        | Ok _ ->
            let commitResult = executeGitCommand workingDir ["commit"; "-m"; message]
            match commitResult with
            | Ok _ -> Ok "Changes committed successfully"
            | Error msg -> Error $"Failed to commit: {msg}"
        | Error msg -> Error $"Failed to stage files: {msg}"
    with
    | ex -> Error $"Failed to commit changes: {ex.Message}"

/// Push changes to remote repository
let pushChanges (workingDir: string) (branch: string) =
    try
        let result = executeGitCommand workingDir ["push"; "origin"; branch]
        match result with
        | Ok _ -> Ok "Changes pushed successfully"
        | Error msg -> Error $"Failed to push: {msg}"
    with
    | ex -> Error $"Failed to push changes: {ex.Message}"

/// Pull latest changes from remote
let pullLatestChanges (workingDir: string) =
    try
        let result = executeGitCommand workingDir ["pull"; "origin"]
        match result with
        | Ok _ -> Ok "Changes pulled successfully"
        | Error msg -> Error $"Failed to pull: {msg}"
    with
    | ex -> Error $"Failed to pull changes: {ex.Message}"

/// Get commit statistics for a repository
let getCommitStats (workingDir: string) (since: DateTime option) =
    try
        let sinceArg = 
            since 
            |> Option.map (fun d -> ["--since"; d.ToString("yyyy-MM-dd")])
            |> Option.defaultValue []
        
        let result = executeGitCommand workingDir (["shortlog"; "-sn"] @ sinceArg)
        match result with
        | Ok output ->
            let lines = output.Split('\n') |> Array.filter (fun s -> s.Trim() <> "")
            let stats = 
                lines 
                |> Array.map (fun line ->
                    let parts = line.Split('\t')
                    if parts.Length >= 2 then
                        let commits = parts.[0].Trim()
                        let author = parts.[1].Trim()
                        (author, int commits)
                    else
                        ("Unknown", 0)
                )
                |> List.ofArray
            Ok stats
        | Error msg -> Error msg
    with
    | ex -> Error $"Failed to get commit stats: {ex.Message}"

/// Get file change statistics
let getFileChangeStats (workingDir: string) (filePath: string option) =
    try
        let fileArg = filePath |> Option.map (fun f -> ["--"; f]) |> Option.defaultValue []
        let result = executeGitCommand workingDir (["log"; "--oneline"; "--numstat"] @ fileArg)
        match result with
        | Ok output ->
            let lines = output.Split('\n') |> Array.filter (fun s -> s.Trim() <> "")
            let stats = ResizeArray<string * int * int>() // file, additions, deletions
            
            for line in lines do
                let parts = line.Split('\t')
                if parts.Length >= 3 then
                    let file = parts.[2]
                    let additions = if parts.[0] = "-" then 0 else int parts.[0]
                    let deletions = if parts.[1] = "-" then 0 else int parts.[1]
                    stats.Add((file, additions, deletions))
            
            Ok (List.ofSeq stats)
        | Error msg -> Error msg
    with
    | ex -> Error $"Failed to get file change stats: {ex.Message}" 
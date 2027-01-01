namespace Samay.Tools

open System
open System.IO
open System.Threading.Tasks
open Samay.Core

module private ArgHelpers =
    let tryArg (name: string) (args: Map<string, string>) = Map.tryFind name args
    let intArg (name: string) (defaultValue: int) (args: Map<string, string>) =
        match Map.tryFind name args with
        | Some s ->
            match Int32.TryParse(s.Trim()) with
            | true, n -> n
            | _ -> defaultValue
        | None -> defaultValue
    let skippedDirs = set [ ".git"; "node_modules"; "bin"; "obj"; ".venv"; "venv"; "dist"; "build"; "coverage-report"; ".vs"; ".idea" ]

/// Read a text file from the workspace.
type ReadFileTool() =
    interface ITool with
        member _.Schema = {
            Name = "fs_read"
            Description = "Read a text file from the project workspace."
            Parameters = [
                { Name = "path"; Type = "string"; Description = "Path relative to the project root"; Required = true }
                { Name = "max_bytes"; Type = "integer"; Description = "Maximum characters to return (default 64000, max 262144)"; Required = false }
            ]
        }
        member _.ExecuteAsync(args, ctx) = task {
            match ArgHelpers.tryArg "path" args with
            | None -> return { Output = "Missing required argument: path"; IsError = true }
            | Some path ->
                match Policy.resolvePath ctx.WorkingDirectory path with
                | Error e -> return { Output = e; IsError = true }
                | Ok full ->
                    if not (File.Exists full) then
                        return { Output = sprintf "File not found: %s" path; IsError = true }
                    else
                        let maxChars =
                            let n = ArgHelpers.intArg "max_bytes" 64000 args
                            if n <= 0 then 64000 else min n 262144
                        let content = File.ReadAllText full
                        let truncated = content.Length > maxChars
                        let text = if truncated then content.Substring(0, maxChars) + "\n...[truncated]" else content
                        return { Output = text; IsError = false }
        }

/// Create or overwrite a text file in the workspace (requires AllowWrite).
type WriteFileTool() =
    interface ITool with
        member _.Schema = {
            Name = "fs_write"
            Description = "Create or overwrite a text file in the project workspace. Requires write permission."
            Parameters = [
                { Name = "path"; Type = "string"; Description = "Path relative to the project root"; Required = true }
                { Name = "content"; Type = "string"; Description = "Full file content to write"; Required = true }
            ]
        }
        member _.ExecuteAsync(args, ctx) = task {
            if not ctx.AllowWrite then
                return { Output = "Write access is disabled by policy (AllowWrite=false)."; IsError = true }
            else
                match ArgHelpers.tryArg "path" args, ArgHelpers.tryArg "content" args with
                | None, _ -> return { Output = "Missing required argument: path"; IsError = true }
                | _, None -> return { Output = "Missing required argument: content"; IsError = true }
                | Some path, Some content ->
                    match Policy.resolvePath ctx.WorkingDirectory path with
                    | Error e -> return { Output = e; IsError = true }
                    | Ok full ->
                        let dir = Path.GetDirectoryName full
                        if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory(dir) |> ignore
                        File.WriteAllText(full, content)
                        return { Output = sprintf "Wrote %d characters to %s" content.Length path; IsError = false }
        }

/// List a directory inside the workspace.
type ListDirTool() =
    interface ITool with
        member _.Schema = {
            Name = "fs_list"
            Description = "List files and directories inside the project workspace."
            Parameters = [
                { Name = "path"; Type = "string"; Description = "Directory relative to the project root (default '.')"; Required = false }
                { Name = "limit"; Type = "integer"; Description = "Maximum entries to return (default 200)"; Required = false }
            ]
        }
        member _.ExecuteAsync(args, ctx) = task {
            let path = ArgHelpers.tryArg "path" args |> Option.defaultValue "."
            let limit = max 1 (min 1000 (ArgHelpers.intArg "limit" 200 args))
            match Policy.resolvePath ctx.WorkingDirectory path with
            | Error e -> return { Output = e; IsError = true }
            | Ok full ->
                if File.Exists full then
                    return { Output = Path.GetFileName full; IsError = false }
                elif not (Directory.Exists full) then
                    return { Output = sprintf "Directory not found: %s" path; IsError = true }
                else
                    let entries =
                        Directory.EnumerateFileSystemEntries(full)
                        |> Seq.map (fun p ->
                            let name = Path.GetFileName p
                            if Directory.Exists p then name + "/" else name)
                        |> Seq.sort
                        |> Seq.truncate limit
                        |> List.ofSeq
                    let suffix =
                        let total = Directory.EnumerateFileSystemEntries(full) |> Seq.length
                        if total > limit then sprintf "\n...[%d of %d entries shown]" limit total else ""
                    return { Output = (String.concat "\n" entries) + suffix; IsError = false }
        }


/// Literal, case-insensitive text search across workspace files.
type SearchFilesTool() =
    interface ITool with
        member _.Schema = {
            Name = "fs_search"
            Description = "Search for a literal, case-insensitive text query in files under the workspace."
            Parameters = [
                { Name = "query"; Type = "string"; Description = "Text to search for"; Required = true }
                { Name = "path"; Type = "string"; Description = "Directory or file relative to project root (default '.')"; Required = false }
                { Name = "max_results"; Type = "integer"; Description = "Maximum matches to return (default 50, max 200)"; Required = false }
            ]
        }
        member _.ExecuteAsync(args, ctx) = task {
            match ArgHelpers.tryArg "query" args with
            | None | Some "" -> return { Output = "Missing required argument: query"; IsError = true }
            | Some query ->
                let path = ArgHelpers.tryArg "path" args |> Option.defaultValue "."
                let maxResults = max 1 (min 200 (ArgHelpers.intArg "max_results" 50 args))
                match Policy.resolvePath ctx.WorkingDirectory path with
                | Error e -> return { Output = e; IsError = true }
                | Ok full ->
                    let files =
                        if File.Exists full then [ full ]
                        elif Directory.Exists full then
                            let rec walk (dir: string) (acc: ResizeArray<string>) =
                                try
                                    // Links are skipped: they can leave the workspace or loop.
                                    for f in Directory.EnumerateFiles dir do
                                        if isNull (FileInfo(f).LinkTarget) then acc.Add f
                                    for d in Directory.EnumerateDirectories dir do
                                        let name = Path.GetFileName d
                                        if not (ArgHelpers.skippedDirs.Contains name) && isNull (DirectoryInfo(d).LinkTarget) then walk d acc
                                with _ -> ()
                            let acc = ResizeArray<string>()
                            walk full acc
                            List.ofSeq acc
                        else []
                    if files.IsEmpty && not (Directory.Exists full || File.Exists full) then
                        return { Output = sprintf "Path not found: %s" path; IsError = true }
                    else
                        let rootFull = Path.GetFullPath ctx.WorkingDirectory
                        let results = ResizeArray<string>()
                        let mutable count = 0
                        for file in files do
                            if count < maxResults then
                                try
                                    let info = FileInfo(file)
                                    if info.Length <= 1048576L then
                                        let text = File.ReadAllText(file)
                                        if not (text.Contains('\000')) then
                                            let lines = text.Split('\n')
                                            let mutable lineNo = 0
                                            while lineNo < lines.Length && count < maxResults do
                                                lineNo <- lineNo + 1
                                                let line = lines.[lineNo - 1]
                                                if line.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 then
                                                    let rel =
                                                        try Path.GetRelativePath(rootFull, file).Replace('\\', '/') with _ -> file
                                                    let snippet =
                                                        let trimmed = line.Trim()
                                                        if trimmed.Length > 200 then trimmed.Substring(0, 200) + "..." else trimmed
                                                    results.Add(sprintf "%s:%d: %s" rel lineNo snippet)
                                                    count <- count + 1
                                with _ -> ()
                        if results.Count = 0 then
                            return { Output = sprintf "No matches for '%s' under %s" query path; IsError = false }
                        else
                            return { Output = String.concat "\n" results; IsError = false }
        }

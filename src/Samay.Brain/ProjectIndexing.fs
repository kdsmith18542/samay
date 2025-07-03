namespace Samay.Brain

open System
open System.IO
open System.Text.Json
open Samay.Brain.Types

/// High-performance project indexing and semantic understanding system
module ProjectIndexing =
    
    type IndexedFile = {
        FilePath: string
        Language: string
        Symbols: ProjectIndexEntry list
        Dependencies: string list
        LastModified: DateTimeOffset
        Checksum: string
    }
    
    type ProjectIndex = {
        ProjectId: string
        RootPath: string
        IndexedFiles: IndexedFile list
        GlobalSymbols: Map<string, ProjectIndexEntry>
        Dependencies: Map<string, string list>
        LastIndexed: DateTimeOffset
        IndexVersion: string
    }
    
    type IndexingProgress = {
        TotalFiles: int
        ProcessedFiles: int
        CurrentFile: string option
        Errors: string list
        StartTime: DateTimeOffset
    }

    /// Language-specific symbol extraction patterns
    let private getLanguagePatterns (language: string) =
        match language.ToLower() with
        | "fsharp" | "fs" ->
            [
                ("function", @"let\s+(\w+)\s*[=\(]")
                ("type", @"type\s+(\w+)\s*[=<]")
                ("module", @"module\s+(\w+)")
                ("namespace", @"namespace\s+([\w\.]+)")
            ]
        | "csharp" | "cs" ->
            [
                ("class", @"class\s+(\w+)")
                ("interface", @"interface\s+(\w+)")
                ("method", @"(public|private|protected|internal)?\s*(static)?\s*\w+\s+(\w+)\s*\(")
                ("property", @"(public|private|protected|internal)?\s*\w+\s+(\w+)\s*\{\s*(get|set)")
                ("namespace", @"namespace\s+([\w\.]+)")
            ]
        | "typescript" | "ts" | "javascript" | "js" ->
            [
                ("function", @"function\s+(\w+)\s*\(")
                ("class", @"class\s+(\w+)")
                ("interface", @"interface\s+(\w+)")
                ("const", @"const\s+(\w+)\s*=")
                ("type", @"type\s+(\w+)\s*=")
            ]
        | "python" | "py" ->
            [
                ("function", @"def\s+(\w+)\s*\(")
                ("class", @"class\s+(\w+)")
                ("variable", @"(\w+)\s*=\s*")
            ]
        | _ ->
            [
                ("function", @"function\s+(\w+)")
                ("class", @"class\s+(\w+)")
                ("variable", @"(\w+)\s*=")
            ]

    /// Extract symbols from source code using regex patterns
    let private extractSymbols (filePath: string) (content: string) (language: string) : ProjectIndexEntry list =
        let patterns = getLanguagePatterns language
        let lines = content.Split([|'\n'|])
        
        patterns
        |> List.collect (fun (symbolType, pattern) ->
            let regex = System.Text.RegularExpressions.Regex(pattern)
            lines
            |> Array.mapi (fun i line ->
                let matches = regex.Matches(line)
                matches
                |> Seq.cast<System.Text.RegularExpressions.Match>
                |> Seq.map (fun m ->
                    let symbolName = if m.Groups.Count > 1 then m.Groups.[1].Value else m.Value
                    {
                        ProjectId = ""
                        FilePath = filePath
                        SymbolName = symbolName
                        SymbolType = symbolType
                        LineNumber = i + 1
                        Summary = $"{symbolType} {symbolName} in {Path.GetFileName(filePath)}"
                        EmbeddingId = Guid.NewGuid().ToString()
                        Timestamp = DateTimeOffset.UtcNow
                    })
                |> Seq.toList)
            |> List.concat)

    /// Determine programming language from file extension
    let private getLanguageFromExtension (filePath: string) =
        match Path.GetExtension(filePath).ToLower() with
        | ".fs" | ".fsx" -> "fsharp"
        | ".cs" -> "csharp"
        | ".ts" -> "typescript"
        | ".js" -> "javascript"
        | ".py" -> "python"
        | ".cpp" | ".c" | ".h" -> "cpp"
        | ".java" -> "java"
        | ".go" -> "go"
        | ".rs" -> "rust"
        | ".php" -> "php"
        | ".rb" -> "ruby"
        | _ -> "text"

    /// Calculate file checksum for change detection
    let private calculateChecksum (content: string) =
        use sha256 = System.Security.Cryptography.SHA256.Create()
        let bytes = System.Text.Encoding.UTF8.GetBytes(content)
        let hash = sha256.ComputeHash(bytes)
        Convert.ToBase64String(hash)

    /// Extract dependencies from source code
    let private extractDependencies (content: string) (language: string) : string list =
        let patterns = 
            match language.ToLower() with
            | "fsharp" | "fs" -> [@"open\s+([\w\.]+)"; @"#r\s+""([^""]+)"""]
            | "csharp" | "cs" -> [@"using\s+([\w\.]+);"]
            | "typescript" | "ts" | "javascript" | "js" -> [@"import.*from\s+['""]([^'""]+)['""]"; @"require\s*\(\s*['""]([^'""]+)['""]"]
            | "python" | "py" -> [@"import\s+([\w\.]+)"; @"from\s+([\w\.]+)\s+import"]
            | _ -> []
        
        patterns
        |> List.collect (fun pattern ->
            let regex = System.Text.RegularExpressions.Regex(pattern)
            let matches = regex.Matches(content)
            matches
            |> Seq.cast<System.Text.RegularExpressions.Match>
            |> Seq.map (fun m -> if m.Groups.Count > 1 then m.Groups.[1].Value else m.Value)
            |> Seq.toList)
        |> List.distinct

    /// Index a single file
    let indexFile (projectId: string) (filePath: string) : IndexedFile option =
        try
            if File.Exists(filePath) then
                let content = File.ReadAllText(filePath)
                let language = getLanguageFromExtension filePath
                let symbols = extractSymbols filePath content language
                let dependencies = extractDependencies content language
                
                Some {
                    FilePath = filePath
                    Language = language
                    Symbols = symbols |> List.map (fun s -> { s with ProjectId = projectId })
                    Dependencies = dependencies
                    LastModified = File.GetLastWriteTime(filePath) |> DateTimeOffset
                    Checksum = calculateChecksum content
                }
            else
                None
        with
        | ex ->
            printfn $"Error indexing file {filePath}: {ex.Message}"
            None

    /// Get all source files in a project directory
    let private getSourceFiles (rootPath: string) : string list =
        let sourceExtensions = [".fs"; ".fsx"; ".cs"; ".ts"; ".js"; ".py"; ".cpp"; ".c"; ".h"; ".java"; ".go"; ".rs"; ".php"; ".rb"]
        let excludeDirs = ["node_modules"; "bin"; "obj"; ".git"; "venv"; "__pycache__"; "target"; "build"]
        
        let rec getAllFiles (dir: string) =
            try
                let dirName = Path.GetFileName(dir)
                if excludeDirs |> List.contains dirName then
                    []
                else
                    let files = Directory.GetFiles(dir) |> Array.toList
                    let subdirs = Directory.GetDirectories(dir) |> Array.toList
                    let subFiles = subdirs |> List.collect getAllFiles
                    files @ subFiles
            with
            | _ -> []
        
        getAllFiles rootPath
        |> List.filter (fun file -> 
            let ext = Path.GetExtension(file).ToLower()
            sourceExtensions |> List.contains ext)

    /// Index an entire project
    let indexProject (projectId: string) (rootPath: string) (progressCallback: IndexingProgress -> unit option) : ProjectIndex =
        let sourceFiles = getSourceFiles rootPath
        let totalFiles = sourceFiles.Length
        
        progressCallback {
            TotalFiles = totalFiles
            ProcessedFiles = 0
            CurrentFile = None
            Errors = []
            StartTime = DateTimeOffset.UtcNow
        } |> ignore
        
        let indexedFiles, errors =
            sourceFiles
            |> List.mapi (fun i filePath ->
                progressCallback {
                    TotalFiles = totalFiles
                    ProcessedFiles = i
                    CurrentFile = Some filePath
                    Errors = []
                    StartTime = DateTimeOffset.UtcNow
                } |> ignore
                
                indexFile projectId filePath)
            |> List.fold (fun (files, errs) result ->
                match result with
                | Some file -> (file :: files, errs)
                | None -> (files, $"Failed to index file" :: errs)) ([], [])
        
        let globalSymbols =
            indexedFiles
            |> List.collect (_.Symbols)
            |> List.map (fun symbol -> (symbol.SymbolName, symbol))
            |> Map.ofList
        
        let dependencies =
            indexedFiles
            |> List.map (fun file -> (file.FilePath, file.Dependencies))
            |> Map.ofList
        
        progressCallback {
            TotalFiles = totalFiles
            ProcessedFiles = totalFiles
            CurrentFile = None
            Errors = errors
            StartTime = DateTimeOffset.UtcNow
        } |> ignore
        
        {
            ProjectId = projectId
            RootPath = rootPath
            IndexedFiles = indexedFiles
            GlobalSymbols = globalSymbols
            Dependencies = dependencies
            LastIndexed = DateTimeOffset.UtcNow
            IndexVersion = "1.0.0"
        }

    /// Save project index to JSON file
    let saveIndex (index: ProjectIndex) (outputPath: string) =
        try
            let json = JsonSerializer.Serialize(index, JsonSerializerOptions(WriteIndented = true))
            let directory = Path.GetDirectoryName(outputPath)
            if not (Directory.Exists(directory)) then
                Directory.CreateDirectory(directory) |> ignore
            File.WriteAllText(outputPath, json)
            Ok()
        with
        | ex -> Error $"Failed to save index: {ex.Message}"

    /// Load project index from JSON file
    let loadIndex (indexPath: string) : ProjectIndex option =
        try
            if File.Exists(indexPath) then
                let json = File.ReadAllText(indexPath)
                let index = JsonSerializer.Deserialize<ProjectIndex>(json)
                Some index
            else
                None
        with
        | ex ->
            printfn $"Error loading index: {ex.Message}"
            None

    /// Search symbols by name across the project
    let searchSymbols (index: ProjectIndex) (query: string) : ProjectIndexEntry list =
        index.GlobalSymbols
        |> Map.toList
        |> List.map snd
        |> List.filter (fun symbol ->
            symbol.SymbolName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            symbol.Summary.Contains(query, StringComparison.OrdinalIgnoreCase))
        |> List.sortBy (fun symbol -> 
            // Prioritize exact matches, then startsWith, then contains
            if symbol.SymbolName.Equals(query, StringComparison.OrdinalIgnoreCase) then 0
            elif symbol.SymbolName.StartsWith(query, StringComparison.OrdinalIgnoreCase) then 1
            else 2)

    /// Get project statistics
    let getProjectStats (index: ProjectIndex) =
        let totalFiles = index.IndexedFiles.Length
        let totalSymbols = index.GlobalSymbols.Count
        let languageStats = 
            index.IndexedFiles
            |> List.groupBy (_.Language)
            |> List.map (fun (lang, files) -> (lang, files.Length))
        let symbolTypeStats =
            index.GlobalSymbols
            |> Map.toList
            |> List.map snd
            |> List.groupBy (_.SymbolType)
            |> List.map (fun (symType, symbols) -> (symType, symbols.Length))
        
        {|
            TotalFiles = totalFiles
            TotalSymbols = totalSymbols
            Languages = languageStats
            SymbolTypes = symbolTypeStats
            LastIndexed = index.LastIndexed
            IndexVersion = index.IndexVersion
        |}

    /// Update index for changed files only (incremental indexing)
    let updateIndex (currentIndex: ProjectIndex) : ProjectIndex =
        let sourceFiles = getSourceFiles currentIndex.RootPath
        let currentFiles = currentIndex.IndexedFiles |> List.map (_.FilePath) |> Set.ofList
        
        // Find new files
        let newFiles = sourceFiles |> List.filter (fun f -> not (currentFiles.Contains(f)))
        
        // Find modified files
        let modifiedFiles = 
            currentIndex.IndexedFiles
            |> List.filter (fun indexedFile ->
                if File.Exists(indexedFile.FilePath) then
                    let currentModified = File.GetLastWriteTime(indexedFile.FilePath) |> DateTimeOffset
                    currentModified > indexedFile.LastModified
                else
                    false)
            |> List.map (_.FilePath)
        
        // Remove deleted files
        let existingFiles = 
            currentIndex.IndexedFiles
            |> List.filter (fun indexedFile -> File.Exists(indexedFile.FilePath))
        
        // Re-index changed and new files
        let filesToReindex = newFiles @ modifiedFiles
        let newIndexedFiles = 
            filesToReindex
            |> List.choose (indexFile currentIndex.ProjectId)
        
        // Combine with unchanged files
        let unchangedFiles = 
            existingFiles
            |> List.filter (fun f -> not (modifiedFiles |> List.contains f.FilePath))
        
        let allIndexedFiles = unchangedFiles @ newIndexedFiles
        
        let globalSymbols =
            allIndexedFiles
            |> List.collect (_.Symbols)
            |> List.map (fun symbol -> (symbol.SymbolName, symbol))
            |> Map.ofList
        
        let dependencies =
            allIndexedFiles
            |> List.map (fun file -> (file.FilePath, file.Dependencies))
            |> Map.ofList
        
        {
            currentIndex with
                IndexedFiles = allIndexedFiles
                GlobalSymbols = globalSymbols
                Dependencies = dependencies
                LastIndexed = DateTimeOffset.UtcNow
        } 
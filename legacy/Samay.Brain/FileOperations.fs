namespace Samay.Brain

open System
open System.IO
open System.Text
open System.Text.RegularExpressions
open System.Threading.Tasks
open System.Collections.Concurrent
open System.Security

/// Represents errors that can occur during file operations
type FileOperationError =
    | FileNotFound of path: string
    | DirectoryNotFound of path: string
    | UnauthorizedAccess of path: string * message: string
    | PathTooLong of path: string
    | IOException of path: string * message: string
    | SecurityException of path: string * message: string
    | NotSupported of message: string
    | InvalidOperation of message: string
    | UnknownError of exn

/// File information with content
[<CLIMutable>]
type FileInfo = {
    Path: string
    Name: string
    Extension: string
    Size: int64
    LastModified: DateTime
    Language: string option
    Content: string option
}

/// Represents a file operation
type FileOperation =
    | Create of filePath: string * content: string
    | Delete of filePath: string

/// Code selection/range
[<CLIMutable>]
type CodeSelection = {
    StartLine: int
    EndLine: int
    StartColumn: int option
    EndColumn: int option
    Content: string
}

/// Supported programming languages
module SupportedLanguages =
    let private languageMap = 
        [
            (".fs", "F#"); (".fsx", "F#"); (".cs", "C#"); (".py", "Python");
            (".js", "JavaScript"); (".ts", "TypeScript"); (".jsx", "JavaScript");
            (".tsx", "TypeScript"); (".rs", "Rust"); (".go", "Go"); (".java", "Java");
            (".cpp", "C++"); (".c", "C"); (".h", "C"); (".hpp", "C++");
            (".php", "PHP"); (".rb", "Ruby"); (".swift", "Swift"); (".kt", "Kotlin");
            (".scala", "Scala"); (".clj", "Clojure"); (".hs", "Haskell");
            (".ml", "OCaml"); (".elm", "Elm"); (".dart", "Dart"); (".lua", "Lua");
            (".r", "R"); (".sql", "SQL"); (".sh", "Shell"); (".bash", "Bash");
            (".zsh", "Zsh"); (".ps1", "PowerShell"); (".yaml", "YAML");
            (".yml", "YAML"); (".json", "JSON"); (".xml", "XML");
            (".html", "HTML"); (".css", "CSS"); (".scss", "SCSS");
            (".sass", "SASS"); (".less", "LESS"); (".md", "Markdown");
            (".tex", "LaTeX")
        ]
        |> Map.ofList
        |> fun m -> new ConcurrentDictionary<_,_>(m)

    /// Get language from file extension (thread-safe)
    let getLanguage (extension: string) =
        let ext = extension.ToLowerInvariant()
        match languageMap.TryGetValue(ext) with
        | true, lang -> Some lang
        | false, _ -> None

    /// Check if extension is a code file (thread-safe)
    let isCodeFile (extension: string) =
        extension.ToLowerInvariant()
        |> languageMap.ContainsKey

/// File operations and code analysis utilities
module FileOperations =
    open System.Security
    
    /// Creates a directory if it doesn't exist
    let ensureDirectory (path: string) = 
        try
            if not (Directory.Exists path) then
                Directory.CreateDirectory path |> ignore
            Ok ()
        with
        | :? UnauthorizedAccessException as ex ->
            Error (UnauthorizedAccess (path, ex.Message))
        | :? PathTooLongException ->
            Error (PathTooLong path)
        | :? IOException as ex ->
            Error (IOException (path, ex.Message))
        | :? System.Security.SecurityException as ex ->
            Error (FileOperationError.SecurityException (path, ex.Message))
        | ex ->
            Error (UnknownError ex)

    /// Reads all text from a file asynchronously with error handling
    let readAllTextAsync (filePath: string) = 
        async {
            try
                if not (File.Exists filePath) then
                    return Error (FileNotFound filePath)
                else
                    use stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous)
                    use reader = new StreamReader(stream, Encoding.UTF8)
                    let! content = reader.ReadToEndAsync() |> Async.AwaitTask
                    return Ok content
            with
            | :? UnauthorizedAccessException as ex ->
                return Error (UnauthorizedAccess (filePath, ex.Message))
            | :? PathTooLongException ->
                return Error (PathTooLong filePath)
            | :? IOException as ex ->
                return Error (IOException (filePath, ex.Message))
            | :? System.Security.SecurityException as ex ->
                return Error (FileOperationError.SecurityException (filePath, ex.Message))
            | ex ->
                return Error (UnknownError ex)
        }

    /// Writes text to a file asynchronously with error handling
    let writeAllTextAsync (filePath: string) (content: string) =
        async {
            try
                let directory = Path.GetDirectoryName(filePath)
                if not (String.IsNullOrEmpty directory) then
                    match ensureDirectory directory with
                    | Error e -> return Error e
                    | Ok _ -> 
                        use stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous)
                        use writer = new StreamWriter(stream, Encoding.UTF8)
                        do! writer.WriteAsync(content) |> Async.AwaitTask
                        return Ok ()
                else
                    use stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous)
                    use writer = new StreamWriter(stream, Encoding.UTF8)
                    do! writer.WriteAsync(content) |> Async.AwaitTask
                    return Ok ()
            with
            | :? UnauthorizedAccessException as ex ->
                return Error (UnauthorizedAccess (filePath, ex.Message))
            | :? PathTooLongException ->
                return Error (PathTooLong filePath)
            | :? IOException as ex ->
                return Error (IOException (filePath, ex.Message))
            | :? System.Security.SecurityException as ex ->
                return Error (FileOperationError.SecurityException (filePath, ex.Message))
            | ex ->
                return Error (UnknownError ex)
        }

    /// Gets file information asynchronously
    let getFileInfoAsync (filePath: string) (includeContent: bool) =
        async {
            try
                if not (File.Exists filePath) then
                    return Error (FileNotFound filePath)
                else
                    let fileInfo = FileInfo(filePath)
                    let language = 
                        fileInfo.Extension 
                        |> SupportedLanguages.getLanguage
                    
                    let! content = 
                        if includeContent then
                            async {
                                match! readAllTextAsync filePath with
                                | Ok c -> return Some c
                                | Error _ -> return None
                            }
                        else
                            async { return None }

                    return Ok {
                        Path = fileInfo.FullName
                        Name = fileInfo.Name
                        Extension = fileInfo.Extension
                        Size = fileInfo.Length
                        LastModified = fileInfo.LastWriteTime
                        Language = language
                        Content = content
                    }
            with
            | :? UnauthorizedAccessException as ex ->
                return Error (UnauthorizedAccess (filePath, ex.Message))
            | :? PathTooLongException ->
                return Error (PathTooLong filePath)
            | :? IOException as ex ->
                return Error (IOException (filePath, ex.Message))
            | :? System.Security.SecurityException as ex ->
                return Error (FileOperationError.SecurityException (filePath, ex.Message))
            | ex ->
                return Error (UnknownError ex)
        }

    /// Gets a range of lines from a file asynchronously
    let readFileLinesAsync (filePath: string) (startLine: int) (endLine: int) =
        async {
            try
                if startLine < 1 || endLine < startLine then
                    return Error (InvalidOperation "Invalid line range")
                elif not (File.Exists filePath) then
                    return Error (FileNotFound filePath)
                else
                    let! lines = File.ReadAllLinesAsync(filePath) |> Async.AwaitTask
                    
                    if startLine > lines.Length then
                        return Error (InvalidOperation (sprintf "Start line %d exceeds file length %d" startLine lines.Length))
                    else
                        let actualEndLine = min endLine lines.Length
                        let selectedLines = lines.[startLine - 1 .. actualEndLine - 1]
                        
                        let selection = {
                            StartLine = startLine
                            EndLine = actualEndLine
                            StartColumn = None
                            EndColumn = None
                            Content = String.Join(Environment.NewLine, selectedLines)
                        }
                        
                        // Get language from file extension
                        let language = 
                            Path.GetExtension(filePath).ToLowerInvariant() 
                            |> SupportedLanguages.getLanguage 
                            |> Option.defaultValue ""
                        
                        return Ok (selection, language)
                
            with ex ->
                return Error (UnknownError ex)
        }

    /// Gets the function/method at the specified line
    let getFunctionAtLineAsync (filePath: string) (lineNumber: int) =
        async {
            if lineNumber < 1 then
                return Error (InvalidOperation "Line number must be greater than 0")
            else
                match! readAllTextAsync filePath with
                | Error e -> return Error e
                | Ok content ->
                    let lines = content.Split([|'\r'; '\n'|], StringSplitOptions.None)
                    
                    if lineNumber > lines.Length then
                        return Error (InvalidOperation "Line number exceeds file length")
                    else
                        // Simple heuristic: find the start of the function by looking for the previous empty line or start of file
                        let mutable startLine = lineNumber - 1  // Convert to 0-based index
                        while startLine > 0 && not (String.IsNullOrWhiteSpace(lines.[startLine - 1])) do
                            startLine <- startLine - 1
                            
                        // Find the end of the function by looking for the next empty line or end of file
                        let mutable endLine = lineNumber - 1
                        while endLine < lines.Length - 1 && not (String.IsNullOrWhiteSpace(lines.[endLine + 1])) do
                            endLine <- endLine + 1
                            
                        let functionContent = String.Join(Environment.NewLine, lines.[startLine..endLine])
                        
                        return Ok {
                            StartLine = startLine + 1  // Convert back to 1-based
                            EndLine = endLine + 1
                            StartColumn = None
                            EndColumn = None
                            Content = functionContent
                        }
        }
        
    /// Write file safely with error handling
    let writeFile (filePath: string) (content: string) : Async<Result<unit, string>> =
        async {
            try
                let directory = Path.GetDirectoryName(filePath)
                if not (String.IsNullOrEmpty(directory)) && not (Directory.Exists(directory)) then
                    Directory.CreateDirectory(directory) |> ignore
                
                do! File.WriteAllTextAsync(filePath, content) |> Async.AwaitTask
                return Ok ()
            with
            | ex -> return Error (sprintf "Failed to write file %s: %s" filePath ex.Message)
        }
    
    /// Extract code selection from file
    let extractCodeSelection (filePath: string) (startLine: int) (endLine: int) : Async<Result<CodeSelection, string>> =
        async {
            let! result = readAllTextAsync filePath
            match result with
            | Ok content ->
                try
                    let lines = content.Split([|'\n'; '\r'|], StringSplitOptions.None)
                    let actualStartLine = max 1 startLine
                    let actualEndLine = min lines.Length endLine
                    
                    if actualStartLine > lines.Length then
                        return Error (sprintf "Start line %d exceeds file length %d" startLine lines.Length)
                    elif actualStartLine > actualEndLine then
                        return Error (sprintf "Start line %d is greater than end line %d" actualStartLine actualEndLine)
                    else
                        let selectedLines = lines.[(actualStartLine - 1)..(actualEndLine - 1)]
                        let selectedContent = String.Join("\n", selectedLines)
                        
                        let selection = {
                            StartLine = actualStartLine
                            EndLine = actualEndLine
                            StartColumn = None
                            EndColumn = None
                            Content = selectedContent
                        }
                        return Ok selection
                with
                | ex -> return Error (sprintf "Failed to extract code selection: %s" ex.Message)
            | Error msg -> return Error (sprintf "%A" msg)
        }
    
    /// Find function/class definitions in code
    let findDefinitions (content: string) (language: string) : string list =
        let patterns = Map [
            ("F#", [
                @"let\s+(\w+)\s*[=\(]"  // Functions
                @"type\s+(\w+)\s*[=<]"  // Types
                @"module\s+(\w+)\s*="   // Modules
            ])
            ("C#", [
                @"(?:public|private|protected|internal)?\s*(?:static\s+)?(?:async\s+)?(?:\w+\s+)*(\w+)\s*\("  // Methods
                @"(?:public|private|protected|internal)?\s*(?:abstract\s+|virtual\s+|override\s+)?class\s+(\w+)"  // Classes
                @"(?:public|private|protected|internal)?\s*interface\s+(\w+)"  // Interfaces
            ])
            ("Python", [
                @"def\s+(\w+)\s*\("      // Functions
                @"class\s+(\w+)\s*[:\(]" // Classes
            ])
            ("JavaScript", [
                @"function\s+(\w+)\s*\("           // Functions
                @"(?:const|let|var)\s+(\w+)\s*=\s*(?:async\s+)?\(" // Arrow functions
                @"class\s+(\w+)\s*[{]"            // Classes
            ])
            ("TypeScript", [
                @"function\s+(\w+)\s*[<\(]"       // Functions
                @"(?:const|let|var)\s+(\w+)\s*=\s*(?:async\s+)?\(" // Arrow functions
                @"class\s+(\w+)\s*[<{]"          // Classes
                @"interface\s+(\w+)\s*[<{]"      // Interfaces
            ])
            ("Rust", [
                @"fn\s+(\w+)\s*[<\(]"            // Functions
                @"struct\s+(\w+)\s*[<{]"         // Structs
                @"enum\s+(\w+)\s*[<{]"           // Enums
                @"trait\s+(\w+)\s*[<{]"          // Traits
            ])
        ]
        
        match patterns.TryFind language with
        | Some patternList ->
            patternList
            |> List.collect (fun pattern ->
                Regex.Matches(content, pattern, RegexOptions.Multiline)
                |> Seq.cast<Match>
                |> Seq.map (fun m -> m.Groups.[1].Value)
                |> Seq.toList
            )
            |> List.distinct
        | None -> []
    
    /// Get current working directory files
    let getCurrentDirectoryFiles (includeHidden: bool) : Result<string list, string> =
        try
            let currentDir = Directory.GetCurrentDirectory()
            let files = 
                Directory.GetFiles(currentDir, "*", SearchOption.TopDirectoryOnly)
                |> Array.filter (fun f -> 
                    includeHidden || not (Path.GetFileName(f).StartsWith(".")))
                |> Array.filter SupportedLanguages.isCodeFile
                |> Array.toList
            Ok files
        with
        | ex -> Error (sprintf "Failed to get current directory files: %A" ex)
    
    /// Create a file operation
    let createFileOperation (operationType: string) (filePath: string) (content: string option) : FileOperation =
        match operationType.ToLower() with
        | "create" -> 
            match content with
            | Some c -> FileOperation.Create (filePath, c)
            | None -> FileOperation.Create (filePath, "")
        | "delete" -> FileOperation.Delete filePath
        | _ -> 
            match content with
            | Some c -> FileOperation.Create (filePath, c)  // Default to create
            | None -> FileOperation.Create (filePath, "")
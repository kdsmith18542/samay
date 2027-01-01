namespace Samay.Agent

open System
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Samay.Core

/// Summary of a project indexing run.
type ProjectIndexResult = {
    ProjectId: string
    Root: string
    FilesIndexed: int
    ChunksIndexed: int
    SymbolsIndexed: int
    SkippedFiles: int
}

/// Indexes workspace files into the Brain as project-index memories (one per file)
/// and code-chunk memories for large code files. Deterministic ids make re-indexing idempotent.
module ProjectIndexer =

    let private skippedDirs =
        set [ ".git"; "node_modules"; "bin"; "obj"; ".venv"; "venv"; "dist"; "build"; "coverage-report"; ".vs"; ".idea"; ".samay"; ".next"; "target" ]

    let private textExtensions =
        set [ ".fs"; ".fsx"; ".fsproj"; ".cs"; ".csproj"; ".ts"; ".tsx"; ".js"; ".jsx"; ".py"; ".go"; ".rs"; ".java"; ".c"; ".h"; ".cpp"; ".md"; ".json"; ".yml"; ".yaml"; ".toml"; ".sh"; ".sql"; ".html"; ".css"; ".vue"; ".svelte" ]

    let private codeExtensions =
        set [ ".fs"; ".fsx"; ".cs"; ".ts"; ".tsx"; ".js"; ".jsx"; ".py"; ".go"; ".rs"; ".java"; ".c"; ".h"; ".cpp"; ".vue"; ".svelte" ]

    let private symbolPatterns = [
        Regex(@"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled)
        Regex(@"^\s*(?:export\s+)?(?:abstract\s+)?class\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled)
        Regex(@"^\s*(?:export\s+)?(?:interface|type|enum)\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled)
        Regex(@"^\s*(?:async\s+)?def\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled)
        Regex(@"^\s*func\s+(?:\([^)]*\)\s*)?([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled)
        Regex(@"^\s*(?:pub\s+)?(?:async\s+)?fn\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled)
        Regex(@"^(?:let|and)\s+(?:rec\s+)?([A-Za-z_][A-Za-z0-9_']*)", RegexOptions.Compiled)
        Regex(@"^\s{0,4}(?:static\s+)?member\s+(?:this\.)?([A-Za-z_][A-Za-z0-9_']*)", RegexOptions.Compiled)
        Regex(@"^\s*module\s+([A-Za-z_][A-Za-z0-9_.]*)", RegexOptions.Compiled)
        Regex(@"^\s*(?:public|private|protected|internal)\s+(?:static\s+)?(?:async\s+)?(?:readonly\s+)?[A-Za-z_][A-Za-z0-9_<>\[\],.? ]*\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled)
    ]

    let private sha256Hex (s: string) =
        use h = SHA256.Create()
        h.ComputeHash(Encoding.UTF8.GetBytes s)
        |> Array.map (fun b -> b.ToString("x2"))
        |> String.concat ""

    let private stableId (s: string) = (sha256Hex s).Substring(0, 32)

    let private languageOf (ext: string) =
        match ext.ToLowerInvariant() with
        | ".fs" | ".fsx" | ".fsproj" -> "fsharp"
        | ".cs" | ".csproj" -> "csharp"
        | ".ts" | ".tsx" -> "typescript"
        | ".js" | ".jsx" -> "javascript"
        | ".py" -> "python"
        | ".go" -> "go"
        | ".rs" -> "rust"
        | ".java" -> "java"
        | ".md" -> "markdown"
        | ".json" -> "json"
        | ".yml" | ".yaml" -> "yaml"
        | ".toml" -> "toml"
        | ".sh" -> "shell"
        | ".sql" -> "sql"
        | ".html" -> "html"
        | ".css" -> "css"
        | other -> other.TrimStart('.')

    let private truncate (maxLen: int) (s: string) =
        if isNull s then ""
        elif s.Length <= maxLen then s
        else s.Substring(0, maxLen) + "\n...[truncated]"

    let private extractSymbols (lines: string[]) : string list =
        let seen = System.Collections.Generic.HashSet<string>()
        let result = ResizeArray<string>()
        for line in lines do
            if result.Count < 40 then
                for pattern in symbolPatterns do
                    let m = pattern.Match line
                    if m.Success && m.Groups.Count > 1 then
                        let name = m.Groups.[1].Value
                        if not (String.IsNullOrWhiteSpace name) && seen.Add name then
                            result.Add name
        List.ofSeq result

    let private collectFiles (root: string) : string list =
        let acc = ResizeArray<string>()
        let rec walk (dir: string) =
            try
                // Links are skipped: they can leave the workspace or loop.
                for f in Directory.EnumerateFiles dir do
                    if isNull (FileInfo(f).LinkTarget) then acc.Add f
                for d in Directory.EnumerateDirectories dir do
                    let name = Path.GetFileName d
                    if not (skippedDirs.Contains name) && isNull (DirectoryInfo(d).LinkTarget) then walk d
            with _ -> ()
        walk root
        List.ofSeq acc

    /// Index a project directory into the memory store. Re-indexing the same files replaces their entries.
    let indexProjectAsync (memory: IMemoryStore) (projectId: string) (root: string) (maxFiles: int) (ct: CancellationToken) : Task<ProjectIndexResult> = task {
        let rootFull = Path.GetFullPath root
        if not (Directory.Exists rootFull) then
            raise (DirectoryNotFoundException(sprintf "Project root not found: %s" root))
        let files = collectFiles rootFull
        let mutable indexed = 0
        let mutable chunks = 0
        let mutable symbolsTotal = 0
        let mutable skipped = 0
        let now = DateTimeOffset.UtcNow
        for file in files do
            if indexed >= maxFiles then
                skipped <- skipped + 1
            else
                try
                    let ext = Path.GetExtension(file).ToLowerInvariant()
                    let info = FileInfo(file)
                    if not (textExtensions.Contains ext) || info.Length > 262144L then
                        skipped <- skipped + 1
                    else
                        let text = File.ReadAllText file
                        if text.Contains('\000') then
                            skipped <- skipped + 1
                        else
                            let relPath = Path.GetRelativePath(rootFull, file).Replace('\\', '/')
                            let lang = languageOf ext
                            let lines = text.Split('\n')
                            let symbols = if codeExtensions.Contains ext then extractSymbols lines else []
                            let symbolText = if symbols.IsEmpty then "(none detected)" else String.concat ", " symbols
                            let summary =
                                sprintf "File: %s\nLanguage: %s | Lines: %d\nSymbols: %s\n\n%s"
                                    relPath lang lines.Length symbolText (truncate 1500 text)
                            let record = {
                                Id = stableId (projectId + ":" + relPath)
                                ProjectId = projectId
                                Kind = "project-index"
                                Title = relPath
                                Content = summary
                                Tags = [ lang; "indexed" ]
                                Importance = 0.4
                                CreatedAt = now
                            }
                            let! _ = memory.StoreAsync(record, ct)
                            indexed <- indexed + 1
                            symbolsTotal <- symbolsTotal + symbols.Length
                            if codeExtensions.Contains ext && lines.Length > 120 then
                                let chunkSize = 120
                                let step = 100
                                let starts =
                                    [ for i in 0 .. 9 do
                                        let start = i * step
                                        if start < lines.Length then yield start ]
                                for chunkIndex, start in List.indexed starts do
                                    let last = min (start + chunkSize - 1) (lines.Length - 1)
                                    let chunkText = String.concat "\n" (lines.[start .. last])
                                    let chunkRecord = {
                                        Id = stableId (sprintf "%s:%s#%d" projectId relPath chunkIndex)
                                        ProjectId = projectId
                                        Kind = "code-chunk"
                                        Title = sprintf "%s [lines %d-%d]" relPath (start + 1) (last + 1)
                                        Content = truncate 4000 chunkText
                                        Tags = [ lang; "chunk" ]
                                        Importance = 0.2
                                        CreatedAt = now
                                    }
                                    let! _ = memory.StoreAsync(chunkRecord, ct)
                                    chunks <- chunks + 1
                with _ ->
                    skipped <- skipped + 1
        return {
            ProjectId = projectId
            Root = rootFull
            FilesIndexed = indexed
            ChunksIndexed = chunks
            SymbolsIndexed = symbolsTotal
            SkippedFiles = skipped
        }
    }

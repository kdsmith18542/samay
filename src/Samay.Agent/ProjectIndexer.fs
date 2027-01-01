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
    /// Files not indexed for any reason, including those counted in FilesOverLimit.
    SkippedFiles: int
    /// Indexable files left out because the file limit was reached.
    FilesOverLimit: int
    /// Entries from earlier runs removed because their file or section no longer exists.
    EntriesRemoved: int
}

/// Indexes workspace files into the Brain as project-index memories (one per file), plus code-chunk
/// and doc-chunk memories that cover the full text of longer files. After a run the project's index
/// matches the files on disk: changed entries are replaced and entries for deleted files are removed.
module ProjectIndexer =

    let private skippedDirs =
        set [ ".git"; "node_modules"; "bin"; "obj"; ".venv"; "venv"; "dist"; "build"; "coverage-report"; ".vs"; ".idea"; ".samay"; ".next"; "target" ]

    let private textExtensions =
        set [ ".fs"; ".fsx"; ".fsproj"; ".cs"; ".csproj"; ".ts"; ".tsx"; ".js"; ".jsx"; ".py"; ".go"; ".rs"; ".java"; ".c"; ".h"; ".cpp"; ".md"; ".mdx"; ".txt"; ".json"; ".yml"; ".yaml"; ".toml"; ".sh"; ".sql"; ".html"; ".css"; ".vue"; ".svelte"; ".kt"; ".kts"; ".swift"; ".rb"; ".php"; ".scala"; ".lua"; ".zig"; ".ps1" ]

    let private codeExtensions =
        set [ ".fs"; ".fsx"; ".cs"; ".ts"; ".tsx"; ".js"; ".jsx"; ".py"; ".go"; ".rs"; ".java"; ".c"; ".h"; ".cpp"; ".vue"; ".svelte"; ".kt"; ".kts"; ".swift"; ".rb"; ".php"; ".scala"; ".lua"; ".zig"; ".ps1" ]

    let private docExtensions = set [ ".md"; ".mdx"; ".html"; ".txt" ]

    /// Files whose whole text is indexed in chunks. Data files such as JSON are left out because
    /// lock files would fill the index; only their opening text is indexed.
    let private chunkedExtensions = codeExtensions + docExtensions + set [ ".sql"; ".sh" ]

    // Include common code and text formats in the extension lists above.

    let private summaryKind = MemoryKinds.ProjectIndex
    let private codeChunkKind = MemoryKinds.CodeChunk
    let private docChunkKind = MemoryKinds.DocChunk

    /// Characters of the file's opening text kept in its project-index entry.
    let private summaryChars = 1500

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
        | ".kt" | ".kts" -> "kotlin"
        | ".swift" -> "swift"
        | ".rb" -> "ruby"
        | ".php" -> "php"
        | ".scala" -> "scala"
        | ".lua" -> "lua"
        | ".zig" -> "zig"
        | ".ps1" -> "powershell"
        | ".md" | ".mdx" -> "markdown"
        | ".txt" -> "text"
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

    /// Split lines into chunks that together cover the whole text, as (first line, last line, text), 1-based.
    /// A chunk ends at maxLines or maxChars, or at a boundary line once it holds minChars.
    /// Consecutive chunks share up to `overlap` lines, except across a boundary.
    let private chunkLines (maxLines: int) (maxChars: int) (minChars: int) (overlap: int) (boundaries: bool[]) (lines: string[]) : (int * int * string) list =
        // Lines longer than a chunk are cut into pieces that keep their line number.
        let pieces =
            [| for i in 0 .. lines.Length - 1 do
                let line = lines.[i]
                if line.Length <= maxChars then yield i, line, boundaries.[i]
                else
                    for start in 0 .. maxChars .. line.Length - 1 do
                        yield i, line.Substring(start, min maxChars (line.Length - start)), (start = 0 && boundaries.[i]) |]
        let chunks = ResizeArray<int * int * string>()
        let mutable start = 0
        while start < pieces.Length do
            let mutable stop = start
            let mutable chars = 0
            let mutable atBoundary = false
            let mutable full = false
            while not full && stop < pieces.Length do
                let _, text, isBoundary = pieces.[stop]
                if stop > start && isBoundary && chars >= minChars then
                    atBoundary <- true
                    full <- true
                elif stop > start && (stop - start >= maxLines || chars + text.Length + 1 > maxChars) then
                    full <- true
                else
                    chars <- chars + text.Length + 1
                    stop <- stop + 1
            let text = pieces.[start .. stop - 1] |> Array.map (fun (_, t, _) -> t) |> String.concat "\n"
            let firstLine, _, _ = pieces.[start]
            let lastLine, _, _ = pieces.[stop - 1]
            if not (String.IsNullOrWhiteSpace text) then
                chunks.Add(firstLine + 1, lastLine + 1, text)
            // Keep the overlap small next to the chunk, so short char-limited chunks still move forward.
            let shared = if atBoundary || stop >= pieces.Length then 0 else min overlap ((stop - start) / 6)
            start <- stop - shared
        List.ofSeq chunks

    /// Markdown headings outside fenced code blocks.
    let private headingLines (lines: string[]) : bool[] =
        let mutable fence = ""
        lines
        |> Array.map (fun line ->
            let t = line.TrimStart()
            if fence <> "" then
                if t.StartsWith fence then fence <- ""
                false
            elif t.StartsWith "```" then
                fence <- "```"
                false
            elif t.StartsWith "~~~" then
                fence <- "~~~"
                false
            else Regex.IsMatch(line, @"^ {0,3}#{1,6}\s"))

    let private chunkFile (ext: string) (lines: string[]) =
        if docExtensions.Contains ext then
            let boundaries = if ext = ".md" then headingLines lines else Array.create lines.Length false
            chunkLines Int32.MaxValue 2000 500 2 boundaries lines
        else
            chunkLines 120 4000 Int32.MaxValue 20 (Array.create lines.Length false) lines

    /// All files under the root in a stable order, and the directories that could not be read.
    let private collectFiles (root: string) : string list * string list =
        let files = ResizeArray<string>()
        let unreadable = ResizeArray<string>()
        let rec walk (dir: string) =
            let subdirs =
                try
                    // Links are skipped: they can leave the workspace or loop.
                    files.AddRange(Directory.GetFiles dir |> Array.filter (fun f -> isNull (FileInfo(f).LinkTarget)))
                    Directory.GetDirectories dir
                    |> Array.filter (fun d -> not (skippedDirs.Contains(Path.GetFileName d)) && isNull (DirectoryInfo(d).LinkTarget))
                with :? IOException | :? UnauthorizedAccessException ->
                    unreadable.Add dir
                    [||]
            for d in subdirs do walk d
        walk root
        files.Sort StringComparer.Ordinal
        List.ofSeq files, List.ofSeq unreadable

    /// Index a project directory into the memory store so that the project's index matches the directory.
    /// A project id stands for one directory: indexing another directory under the same id replaces the
    /// first one's index. Notes, workflows and failures are never touched. All changes are saved together,
    /// so an interrupted run leaves the previous index as it was.
    let indexProjectAsync (memory: IMemoryStore) (projectId: string) (root: string) (maxFiles: int) (ct: CancellationToken) : Task<ProjectIndexResult> = task {
        let rootFull = Path.GetFullPath root
        if not (Directory.Exists rootFull) then
            raise (DirectoryNotFoundException(sprintf "Project root not found: %s" root))
        let relative (path: string) = Path.GetRelativePath(rootFull, path).Replace('\\', '/')
        let files, unreadableDirs = collectFiles rootFull
        if List.contains rootFull unreadableDirs then
            raise (UnauthorizedAccessException(sprintf "Project root cannot be read: %s" root))
        let records = ResizeArray<MemoryRecord>()
        let unreadableFiles = ResizeArray<string>()
        let mutable indexed = 0
        let mutable chunks = 0
        let mutable symbolsTotal = 0
        let mutable skipped = 0
        let mutable overLimit = 0
        let now = DateTimeOffset.UtcNow
        for file in files do
            ct.ThrowIfCancellationRequested()
            let ext = Path.GetExtension(file).ToLowerInvariant()
            let relPath = relative file
            try
                if not (textExtensions.Contains ext) || FileInfo(file).Length > 262144L then
                    skipped <- skipped + 1
                elif indexed >= maxFiles then
                    skipped <- skipped + 1
                    overLimit <- overLimit + 1
                else
                    let text = File.ReadAllText file
                    if text.Contains('\000') then
                        skipped <- skipped + 1
                    else
                        let lang = languageOf ext
                        let lines = text.Split('\n')
                        let symbols = if codeExtensions.Contains ext then extractSymbols lines else []
                        let symbolText = if symbols.IsEmpty then "(none detected)" else String.concat ", " symbols
                        records.Add {
                            Id = stableId (projectId + ":" + relPath)
                            ProjectId = projectId
                            Kind = summaryKind
                            Title = relPath
                            Content =
                                sprintf "File: %s\nLanguage: %s | Lines: %d\nSymbols: %s\n\n%s"
                                    relPath lang lines.Length symbolText (truncate summaryChars text)
                            Tags = [ lang; "indexed" ]
                            Importance = 0.4
                            CreatedAt = now
                        }
                        indexed <- indexed + 1
                        symbolsTotal <- symbolsTotal + symbols.Length
                        // Shorter files are already complete in their project-index entry.
                        if chunkedExtensions.Contains ext && text.Length > summaryChars then
                            for chunkIndex, (first, last, chunkText) in List.indexed (chunkFile ext lines) do
                                records.Add {
                                    Id = stableId (sprintf "%s:%s#%d" projectId relPath chunkIndex)
                                    ProjectId = projectId
                                    Kind = if docExtensions.Contains ext then docChunkKind else codeChunkKind
                                    Title = sprintf "%s [lines %d-%d]" relPath first last
                                    Content = chunkText
                                    Tags = [ lang; "chunk" ]
                                    Importance = 0.2
                                    CreatedAt = now
                                }
                                chunks <- chunks + 1
            with :? IOException | :? UnauthorizedAccessException ->
                skipped <- skipped + 1
                unreadableFiles.Add relPath

        // Entries of files that exist but could not be read this time are kept.
        let couldNotRead (title: string) =
            unreadableFiles.Exists(fun f -> title = f || title.StartsWith(f + " [lines ", StringComparison.Ordinal))
            || unreadableDirs |> List.exists (fun d -> title.StartsWith(relative d + "/", StringComparison.Ordinal))
        let current = records |> Seq.map (fun r -> r.Id) |> Set.ofSeq
        let! existing = memory.ListByKindAsync(projectId, [ summaryKind; codeChunkKind; docChunkKind ], ct)
        let stale =
            existing
            |> List.filter (fun r ->
                // The tags tell index entries from notes that were stored by hand with the same kind.
                (List.contains "indexed" r.Tags || List.contains "chunk" r.Tags)
                && not (current.Contains r.Id)
                && not (couldNotRead r.Title))
            |> List.map (fun r -> r.Id)
        do! memory.ApplyAsync(List.ofSeq records, stale, ct)
        return {
            ProjectId = projectId
            Root = rootFull
            FilesIndexed = indexed
            ChunksIndexed = chunks
            SymbolsIndexed = symbolsTotal
            SkippedFiles = skipped
            FilesOverLimit = overLimit
            EntriesRemoved = stale.Length
        }
    }

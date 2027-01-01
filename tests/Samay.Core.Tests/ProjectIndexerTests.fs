module Samay.Core.Tests.ProjectIndexerTests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory
open Samay.Agent

let private mkTempDir () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-index-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    dir

let private mkStore () =
    let dir = mkTempDir ()
    let db = Path.Combine(dir, "samay.db")
    let store = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient)
    (store :> IMemoryStore).InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
    store

let private createSampleProject () =
    let root = mkTempDir ()
    Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
    Directory.CreateDirectory(Path.Combine(root, "node_modules")) |> ignore
    File.WriteAllText(Path.Combine(root, "src", "main.fs"), "module Main\n\nlet greet name =\n    sprintf \"hello %s\" name\n\nlet enableWal () = \"SQLite WAL mode enables concurrent reads\"\n")
    File.WriteAllText(Path.Combine(root, "src", "app.py"), "def compute(x):\n    return x * 2\n\nclass Worker:\n    pass\n")
    File.WriteAllText(Path.Combine(root, "README.md"), "# Sample project\nThis project demonstrates indexing.\n")
    File.WriteAllText(Path.Combine(root, "data.bin"), "not indexed")
    File.WriteAllText(Path.Combine(root, "node_modules", "ignored.js"), "function shouldNotBeIndexed() {}\n")
    // 260-line code file, about 13,000 characters: 4,000 characters per chunk gives 4 chunks
    let big = String.concat "\n" [ for i in 1 .. 260 -> sprintf "export function handler%d(): number { return %d; }" i i ]
    File.WriteAllText(Path.Combine(root, "src", "big.ts"), big)
    root

[<Fact>]
let ``indexes files, extracts symbols and chunks large code files`` () : Task = task {
    let root = createSampleProject ()
    let store = mkStore ()
    let memory = store :> IMemoryStore
    let! result = ProjectIndexer.indexProjectAsync memory "p1" root 100 CancellationToken.None
    Assert.Equal(4, result.FilesIndexed)
    Assert.Equal(4, result.ChunksIndexed)
    Assert.True(result.SymbolsIndexed > 0)
    Assert.Equal(1, result.SkippedFiles)

    let! recent = memory.RecentAsync(Some "p1", 1000, CancellationToken.None)
    let fileEntries = recent |> List.filter (fun m -> m.Kind = "project-index")
    Assert.Equal(4, fileEntries.Length)
    let mainEntry = fileEntries |> List.find (fun m -> m.Title = "src/main.fs")
    Assert.Contains("greet", mainEntry.Content)
    Assert.Contains("fsharp", mainEntry.Tags)
    let chunkEntries = recent |> List.filter (fun m -> m.Kind = "code-chunk")
    Assert.Equal(4, chunkEntries.Length)
    for i in 1 .. 260 do
        Assert.Contains(chunkEntries, fun c -> c.Content.Contains(sprintf "handler%d()" i))
    Assert.DoesNotContain(recent, fun m -> m.Title.Contains("node_modules"))
}

[<Fact>]
let ``indexes additional text and code file types`` () : Task = task {
    let root = mkTempDir ()
    File.WriteAllText(Path.Combine(root, "notes.txt"), "Plain text notes about zanzibar.")
    File.WriteAllText(Path.Combine(root, "main.kt"), "fun main() { println(\"hello\") }")
    File.WriteAllText(Path.Combine(root, "app.rb"), "def greet(name)\n  puts name\nend")
    File.WriteAllText(Path.Combine(root, "page.mdx"), "# Title\nSome docs")
    let memory = mkStore () :> IMemoryStore
    let! result = ProjectIndexer.indexProjectAsync memory "p1" root 100 CancellationToken.None
    Assert.Equal(4, result.FilesIndexed)
    let! records =
        memory.ListByKindAsync(
            "p1",
            [ MemoryKinds.ProjectIndex; MemoryKinds.CodeChunk; MemoryKinds.DocChunk ],
            CancellationToken.None)
    let byTitle title = records |> List.find (fun record -> record.Title = title)
    Assert.Contains("text", (byTitle "notes.txt").Tags)
    Assert.Contains("kotlin", (byTitle "main.kt").Tags)
    Assert.Contains("ruby", (byTitle "app.rb").Tags)
    Assert.Contains("markdown", (byTitle "page.mdx").Tags)
    let! hits = memory.SearchAsync({ Query = "zanzibar"; ProjectId = Some "p1"; Kind = None; Limit = 5 }, CancellationToken.None)
    Assert.Contains(hits, fun hit -> hit.Record.Title = "notes.txt")
}

[<Fact>]
let ``indexed files are searchable through hybrid memory search`` () : Task = task {
    let root = createSampleProject ()
    let store = mkStore ()
    let memory = store :> IMemoryStore
    let! _ = ProjectIndexer.indexProjectAsync memory "p1" root 100 CancellationToken.None
    let! hits = memory.SearchAsync({ Query = "SQLite WAL mode concurrent reads"; ProjectId = Some "p1"; Kind = Some "project-index"; Limit = 5 }, CancellationToken.None)
    Assert.NotEmpty(hits)
    Assert.Equal("src/main.fs", hits.Head.Record.Title)
}

[<Fact>]
let ``re-indexing is idempotent`` () : Task = task {
    let root = createSampleProject ()
    let store = mkStore ()
    let memory = store :> IMemoryStore
    let! first = ProjectIndexer.indexProjectAsync memory "p1" root 100 CancellationToken.None
    let! second = ProjectIndexer.indexProjectAsync memory "p1" root 100 CancellationToken.None
    Assert.Equal(first.FilesIndexed, second.FilesIndexed)
    let! recent = memory.RecentAsync(Some "p1", 1000, CancellationToken.None)
    Assert.Equal(first.FilesIndexed + first.ChunksIndexed, recent.Length)
}

[<Fact>]
let ``indexing respects the max files limit`` () : Task = task {
    let root = createSampleProject ()
    let store = mkStore ()
    let memory = store :> IMemoryStore
    let! result = ProjectIndexer.indexProjectAsync memory "p1" root 2 CancellationToken.None
    Assert.Equal(2, result.FilesIndexed)
    Assert.True(result.SkippedFiles >= 3)
}

[<Fact>]
let ``indexing a missing directory throws`` () : Task = task {
    let store = mkStore ()
    let memory = store :> IMemoryStore
    let missing = Path.Combine(Path.GetTempPath(), "samay-missing-" + Guid.NewGuid().ToString("N"))
    let! ex = Assert.ThrowsAsync<DirectoryNotFoundException>(fun () -> ProjectIndexer.indexProjectAsync memory "p1" missing 10 CancellationToken.None)
    Assert.Contains("Project root not found", ex.Message)
}

let private index (memory: IMemoryStore) (root: string) (maxFiles: int) =
    ProjectIndexer.indexProjectAsync memory "p1" root maxFiles CancellationToken.None

let private entries (memory: IMemoryStore) =
    memory.ListByKindAsync("p1", [ "project-index"; "code-chunk"; "doc-chunk" ], CancellationToken.None)

let private search (memory: IMemoryStore) (query: string) =
    memory.SearchAsync({ Query = query; ProjectId = Some "p1"; Kind = None; Limit = 5 }, CancellationToken.None)

/// Line numbers covered by the chunks of one file.
let private coveredLines (file: string) (records: MemoryRecord list) =
    records
    |> List.choose (fun r ->
        let m = Text.RegularExpressions.Regex.Match(r.Title, @"^(.*) \[lines (\d+)-(\d+)\]$")
        if m.Success && m.Groups.[1].Value = file then Some (int m.Groups.[2].Value, int m.Groups.[3].Value) else None)
    |> List.collect (fun (first, last) -> [ first .. last ])
    |> Set.ofList

[<Fact>]
let ``text past the opening of a Markdown file is searchable`` () : Task = task {
    let root = mkTempDir ()
    let lines =
        [ yield "# Guide"
          for i in 1 .. 300 do yield sprintf "Ordinary sentence number %d." i
          yield "## Rotation"
          yield "The zanzibar credential rotates quarterly." ]
    File.WriteAllText(Path.Combine(root, "guide.md"), String.concat "\n" lines)
    let memory = mkStore () :> IMemoryStore
    let! result = index memory root 100
    Assert.True(result.ChunksIndexed > 1)
    let! hits = search memory "zanzibar credential"
    Assert.NotEmpty hits
    Assert.Equal("doc-chunk", hits.Head.Record.Kind)
    Assert.Equal("guide.md [lines 302-303]", hits.Head.Record.Title)
    let! records = entries memory
    Assert.Equal<Set<int>>(set [ 1 .. lines.Length ], coveredLines "guide.md" records)
}

[<Fact>]
let ``a heading inside a code fence does not start a section`` () : Task = task {
    let root = mkTempDir ()
    let filler = String.replicate 60 "Some words here. "
    let text = String.concat "\n" [ "# Top"; filler; "```sh"; "# not a heading"; "run"; "```"; "# Next"; filler ]
    File.WriteAllText(Path.Combine(root, "a.md"), text)
    let memory = mkStore () :> IMemoryStore
    let! _ = index memory root 100
    let! records = entries memory
    let titles = records |> List.filter (fun r -> r.Kind = "doc-chunk") |> List.map (fun r -> r.Title) |> List.sort
    Assert.Equal<string list>([ "a.md [lines 1-6]"; "a.md [lines 7-8]" ], titles)
}

[<Fact>]
let ``long code files and very long lines are indexed to the end`` () : Task = task {
    let root = mkTempDir ()
    let code = [ for i in 1 .. 2000 -> sprintf "let value%d = %d" i i ]
    File.WriteAllText(Path.Combine(root, "big.fs"), String.concat "\n" code)
    File.WriteAllText(Path.Combine(root, "oneline.md"), String.replicate 2000 "word " + "pineapple")
    let memory = mkStore () :> IMemoryStore
    let! _ = index memory root 100
    let! records = entries memory
    Assert.Equal<Set<int>>(set [ 1 .. 2000 ], coveredLines "big.fs" records)
    Assert.Contains(records, fun r -> r.Kind = "doc-chunk" && r.Content.Contains "pineapple")
    Assert.All(records |> List.filter (fun r -> r.Kind <> "project-index"), fun r -> Assert.True(r.Content.Length <= 4000))
}

[<Fact>]
let ``re-indexing removes deleted, renamed and shortened content but keeps notes`` () : Task = task {
    let root = mkTempDir ()
    let path name = Path.Combine(root, name)
    let long = String.concat "\n" [ for i in 1 .. 400 -> sprintf "Sentence %d about walrus." i ]
    for name in [ "gone.md"; "old.md"; "short.md" ] do File.WriteAllText(path name, long)
    let memory = mkStore () :> IMemoryStore
    let note = {
        Id = "note"; ProjectId = "p1"; Kind = "project-index"; Title = "My note"; Content = "Stored by hand"
        Tags = []; Importance = 0.5; CreatedAt = DateTimeOffset.UtcNow }
    let! _ = memory.StoreAsync(note, CancellationToken.None)
    let! _ = memory.StoreAsync({ note with Id = "other"; ProjectId = "p2"; Tags = [ "indexed" ] }, CancellationToken.None)
    let! _ = index memory root 100
    File.Delete(path "gone.md")
    File.Move(path "old.md", path "new.md")
    File.WriteAllText(path "short.md", "Now short.")
    let! result = index memory root 100
    Assert.True(result.EntriesRemoved > 0)
    let! records = entries memory
    let files = records |> List.map (fun r -> r.Title.Split(" [lines ").[0]) |> Set.ofList
    Assert.Equal<Set<string>>(set [ "My note"; "new.md"; "short.md" ], files)
    Assert.Empty(coveredLines "short.md" records)
    let! other = memory.GetAsync("other", CancellationToken.None)
    Assert.True other.IsSome
    let! again = index memory root 100
    Assert.Equal(0, again.EntriesRemoved)
}

[<Fact>]
let ``files left out by the limit are reported`` () : Task = task {
    let memory = mkStore () :> IMemoryStore
    let! result = index memory (createSampleProject ()) 3
    Assert.Equal(3, result.FilesIndexed)
    Assert.Equal(1, result.FilesOverLimit)
}

[<Fact>]
let ``a cancelled run leaves the previous index in place`` () : Task = task {
    let root = createSampleProject ()
    let memory = mkStore () :> IMemoryStore
    let! _ = index memory root 100
    let! before = entries memory
    File.Delete(Path.Combine(root, "README.md"))
    use cts = new CancellationTokenSource()
    cts.Cancel()
    let! _ = Assert.ThrowsAnyAsync<OperationCanceledException>(fun () -> ProjectIndexer.indexProjectAsync memory "p1" root 100 cts.Token)
    let! after = entries memory
    Assert.Equal(before.Length, after.Length)
}

[<Fact>]
let ``entries of a file that cannot be read are kept`` () : Task = task {
    // Permission bits do not stop root or apply on Windows.
    if not (OperatingSystem.IsWindows()) && Environment.UserName <> "root" then
        let root = createSampleProject ()
        let memory = mkStore () :> IMemoryStore
        let! _ = index memory root 100
        let! before = entries memory
        let src = Path.Combine(root, "src")
        let readme = Path.Combine(root, "README.md")
        File.SetUnixFileMode(src, UnixFileMode.None)
        File.SetUnixFileMode(readme, UnixFileMode.None)
        try
            let! result = index memory root 100
            Assert.Equal(0, result.EntriesRemoved)
            let! after = entries memory
            Assert.Equal(before.Length, after.Length)
        finally
            File.SetUnixFileMode(src, UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)
            File.SetUnixFileMode(readme, UnixFileMode.UserRead ||| UnixFileMode.UserWrite)
}

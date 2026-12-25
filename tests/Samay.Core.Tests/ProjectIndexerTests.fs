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
    // 260-line code file to trigger chunking (chunk size 120, step 100 -> 3 chunks)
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
    Assert.Equal(3, result.ChunksIndexed)
    Assert.True(result.SymbolsIndexed > 0)
    Assert.Equal(1, result.SkippedFiles)

    let! recent = memory.RecentAsync(Some "p1", 1000, CancellationToken.None)
    let fileEntries = recent |> List.filter (fun m -> m.Kind = "project-index")
    Assert.Equal(4, fileEntries.Length)
    let mainEntry = fileEntries |> List.find (fun m -> m.Title = "src/main.fs")
    Assert.Contains("greet", mainEntry.Content)
    Assert.Contains("fsharp", mainEntry.Tags)
    let chunkEntries = recent |> List.filter (fun m -> m.Kind = "code-chunk")
    Assert.Equal(3, chunkEntries.Length)
    Assert.Contains(chunkEntries, fun c -> c.Title.Contains("src/big.ts [lines 1-120]"))
    Assert.DoesNotContain(recent, fun m -> m.Title.Contains("node_modules"))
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

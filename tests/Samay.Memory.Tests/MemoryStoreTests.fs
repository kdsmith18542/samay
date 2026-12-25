module Samay.Memory.Tests.MemoryStoreTests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory

let private mkDbPath () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-mem-" + Guid.NewGuid().ToString("N"))
    Path.Combine(dir, "samay.db")

let private mkStore () =
    let db = mkDbPath ()
    let store = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient)
    (store :> IMemoryStore).InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
    store, db

let private memory project kind title content =
    {
        Id = Guid.NewGuid().ToString("N")
        ProjectId = project
        Kind = kind
        Title = title
        Content = content
        Tags = []
        Importance = 0.5
        CreatedAt = DateTimeOffset.UtcNow
    }

[<Fact>]
let ``stored memories can be fetched, listed and deleted`` () : Task = task {
    let store, _ = mkStore ()
    let memoryStore = store :> IMemoryStore
    let m = memory "p1" "note" "WAL mode" "SQLite WAL mode improves concurrent reads."
    let! saved = memoryStore.StoreAsync(m, CancellationToken.None)
    let! got = memoryStore.GetAsync(saved.Id, CancellationToken.None)
    Assert.True(got.IsSome)
    Assert.Equal("WAL mode", got.Value.Title)
    let! recent = memoryStore.RecentAsync(Some "p1", 10, CancellationToken.None)
    Assert.Equal(1, recent.Length)
    let! deleted = memoryStore.DeleteAsync(saved.Id, CancellationToken.None)
    Assert.True(deleted)
    let! gone = memoryStore.GetAsync(saved.Id, CancellationToken.None)
    Assert.True(gone.IsNone)
}

[<Fact>]
let ``search ranks the most relevant memory first`` () : Task = task {
    let store, _ = mkStore ()
    let memoryStore = store :> IMemoryStore
    let! _ = memoryStore.StoreAsync(memory "p1" "note" "SQLite WAL mode" "SQLite WAL mode improves concurrent reads for the Brain database.", CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p1" "note" "React styling" "Use CSS modules for React component styling.", CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p1" "note" "Deployment checklist" "Deploy the service behind nginx with TLS certificates.", CancellationToken.None)
    let! hits = memoryStore.SearchAsync({ Query = "sqlite database journal mode"; ProjectId = Some "p1"; Kind = None; Limit = 5 }, CancellationToken.None)
    Assert.NotEmpty(hits)
    Assert.Equal("SQLite WAL mode", hits.Head.Record.Title)
    Assert.True(hits.Head.Score > 0.0)
}

[<Fact>]
let ``search supports project and kind filters`` () : Task = task {
    let store, _ = mkStore ()
    let memoryStore = store :> IMemoryStore
    let! _ = memoryStore.StoreAsync(memory "p1" "decision" "Use SQLite" "We chose SQLite for persistence.", CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p2" "decision" "Use Postgres" "We chose Postgres for persistence.", CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p1" "code" "SQLite helper" "A small SQLite wrapper module.", CancellationToken.None)
    let! p1 = memoryStore.SearchAsync({ Query = "sqlite persistence"; ProjectId = Some "p1"; Kind = None; Limit = 10 }, CancellationToken.None)
    Assert.Equal(2, p1.Length)
    Assert.All(p1, fun h -> Assert.Equal("p1", h.Record.ProjectId))
    let! decisions = memoryStore.SearchAsync({ Query = "sqlite persistence"; ProjectId = Some "p1"; Kind = Some "decision"; Limit = 10 }, CancellationToken.None)
    Assert.Equal(1, decisions.Length)
    Assert.Equal("decision", decisions.Head.Record.Kind)
}

[<Fact>]
let ``memories persist across store instances`` () : Task = task {
    let db = mkDbPath ()
    let first = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient)
    let! saved = (first :> IMemoryStore).StoreAsync(memory "p1" "note" "Persistent note" "This should survive reopening.", CancellationToken.None)
    let second = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient)
    let! got = (second :> IMemoryStore).GetAsync(saved.Id, CancellationToken.None)
    Assert.True(got.IsSome)
    Assert.Equal("Persistent note", got.Value.Title)
}

[<Fact>]
let ``workflow search finds the most similar recorded workflow`` () : Task = task {
    let store, _ = mkStore ()
    let learning = store :> ILearningStore
    let! _ = learning.RecordWorkflowAsync({ Id = 0L; ProjectId = "p1"; Title = "Fix flaky pytest fixtures"; Description = "Tests intermittently failed because fixtures were shared."; Plan = "Make fixtures function-scoped and reset state."; Result = "Tests stable."; Tags = [ "pytest"; "testing" ]; Verified = true; CreatedAt = DateTimeOffset.UtcNow }, CancellationToken.None)
    let! _ = learning.RecordWorkflowAsync({ Id = 0L; ProjectId = "p1"; Title = "Add dark mode toggle"; Description = "Theme switching in the settings UI."; Plan = "Add CSS variables and persist preference."; Result = "Toggle shipped."; Tags = [ "ui" ]; Verified = true; CreatedAt = DateTimeOffset.UtcNow }, CancellationToken.None)
    let! results = learning.SearchWorkflowsAsync("pytest fixtures failing intermittently", Some "p1", 5, CancellationToken.None)
    Assert.NotEmpty(results)
    Assert.Equal("Fix flaky pytest fixtures", results.Head.Title)
    Assert.True(results.Head.Id > 0L)
}

[<Fact>]
let ``failures can be recorded and listed newest first`` () : Task = task {
    let store, _ = mkStore ()
    let learning = store :> ILearningStore
    let! first = learning.RecordFailureAsync({ Id = 0L; ProjectId = "p1"; Title = "First failure"; Description = "d1"; Error = "e1"; Attempt = "a1"; CreatedAt = DateTimeOffset.UtcNow }, CancellationToken.None)
    let! second = learning.RecordFailureAsync({ Id = 0L; ProjectId = "p1"; Title = "Second failure"; Description = "d2"; Error = "e2"; Attempt = "a2"; CreatedAt = DateTimeOffset.UtcNow }, CancellationToken.None)
    Assert.True(second.Id > first.Id)
    let! items = learning.ListFailuresAsync(Some "p1", 10, CancellationToken.None)
    Assert.Equal(2, items.Length)
    Assert.Equal("Second failure", items.Head.Title)
}

let private mkAuditEvent (i: int) : AuditEvent =
    {
        Timestamp = DateTimeOffset.UtcNow
        Actor = "tester"
        Action = "test.action"
        Resource = "unit"
        Outcome = "ok"
        Detail = sprintf "event %d" i
    }

[<Fact>]
let ``audit log stores events newest first`` () : Task = task {
    let store, _ = mkStore ()
    let audit = store :> IAuditLog
    do! audit.WriteAsync(mkAuditEvent 1, CancellationToken.None)
    do! audit.WriteAsync(mkAuditEvent 2, CancellationToken.None)
    do! audit.WriteAsync(mkAuditEvent 3, CancellationToken.None)
    let! events = audit.ListAsync(2, CancellationToken.None)
    Assert.Equal(2, events.Length)
    Assert.Equal("event 3", events.Head.Detail)
    Assert.Equal("event 2", events.[1].Detail)
}

[<Fact>]
let ``hash embedder is deterministic and normalizes vectors`` () =
    let embedder = HashEmbedder()
    let a = embedder.Embed "SQLite database storage"
    let b = embedder.Embed "SQLite database storage"
    let c = embedder.Embed "completely different topic"
    Assert.Equal(256, a.Length)
    Assert.Equal<float32>(a, b)
    let norm = a |> Array.sumBy (fun x -> float x * float x) |> sqrt
    Assert.InRange(norm, 0.999, 1.001)
    let sim = Vectors.cosine a b
    let unrelated = Vectors.cosine a c
    Assert.InRange(sim, 0.999, 1.001)
    Assert.True(unrelated < sim)
    let empty : float32 array = [||]
    Assert.Equal(0.0, Vectors.cosine empty a)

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

let private mkStoreWith (embedder: IEmbeddingClient) =
    let db = mkDbPath ()
    let store = SqliteMemoryStore(db, embedder)
    (store :> IMemoryStore).InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
    store, db

let private mkStore () =
    mkStoreWith (HashEmbedder() :> IEmbeddingClient)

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
let ``recent memories can exclude index entries`` () : Task = task {
    let store, _ = mkStore ()
    let memoryStore = store :> IMemoryStore
    let! _ = memoryStore.StoreAsync(memory "p1" "note" "Meeting note" "Keep this note visible.", CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p1" "project-index" "src/a.fs" "module A", CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p1" "code-chunk" "src/a.fs [lines 1-2]" "module A", CancellationToken.None)
    let! all = memoryStore.RecentAsync(Some "p1", 10, CancellationToken.None)
    Assert.Equal(3, all.Length)
    let! notes = memoryStore.RecentExcludingKindsAsync(Some "p1", MemoryKinds.indexKinds, 10, CancellationToken.None)
    Assert.Equal(1, notes.Length)
    Assert.Equal("Meeting note", notes.Head.Title)
    let! chunks = memoryStore.RecentFilteredAsync(Some "p1", Some "code-chunk", [], 10, CancellationToken.None)
    Assert.Equal(1, chunks.Length)
    Assert.Equal("code-chunk", chunks.Head.Kind)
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
    let! _ = learning.RecordWorkflowAsync({ Id = 0L; ProjectId = "p1"; Title = "Fix flaky pytest fixtures"; Description = "Tests intermittently failed because fixtures were shared."; Plan = "Make fixtures function-scoped and reset state."; Result = "Tests stable."; Tags = [ "pytest"; "testing" ]; Verified = true; Evidence = "tests pass"; CreatedAt = DateTimeOffset.UtcNow }, CancellationToken.None)
    let! _ = learning.RecordWorkflowAsync({ Id = 0L; ProjectId = "p1"; Title = "Add dark mode toggle"; Description = "Theme switching in the settings UI."; Plan = "Add CSS variables and persist preference."; Result = "Toggle shipped."; Tags = [ "ui" ]; Verified = true; Evidence = "tests pass"; CreatedAt = DateTimeOffset.UtcNow }, CancellationToken.None)
    let! results = learning.SearchWorkflowsAsync("pytest fixtures failing intermittently", Some "p1", 5, CancellationToken.None)
    Assert.NotEmpty(results)
    Assert.Equal("Fix flaky pytest fixtures", results.Head.Title)
    Assert.True(results.Head.Id > 0L)
}

[<Fact>]
let ``failures can be recorded and listed newest first`` () : Task = task {
    let store, _ = mkStore ()
    let learning = store :> ILearningStore
    let! first = learning.RecordFailureAsync({ Id = 0L; ProjectId = "p1"; Title = "First failure"; Description = "d1"; Error = "e1"; Attempt = "a1"; CreatedAt = DateTimeOffset.UtcNow; ResolvedByWorkflowId = None }, CancellationToken.None)
    let! second = learning.RecordFailureAsync({ Id = 0L; ProjectId = "p1"; Title = "Second failure"; Description = "d2"; Error = "e2"; Attempt = "a2"; CreatedAt = DateTimeOffset.UtcNow; ResolvedByWorkflowId = None }, CancellationToken.None)
    Assert.True(second.Id > first.Id)
    let! items = learning.ListFailuresAsync(Some "p1", 10, CancellationToken.None)
    Assert.Equal(2, items.Length)
    Assert.Equal("Second failure", items.Head.Title)
}

let private failure title description error attempt : FailureRecord =
    { Id = 0L; ProjectId = "p1"; Title = title; Description = description; Error = error; Attempt = attempt; CreatedAt = DateTimeOffset.UtcNow; ResolvedByWorkflowId = None }

[<Fact>]
let ``failure search finds the matching attempt, not the newest`` () : Task = task {
    let store, _ = mkStore ()
    let learning = store :> ILearningStore
    let! _ = learning.RecordFailureAsync(failure "Raise SQLite busy timeout" "Fix locked database" "SQLITE_BUSY: database is locked" "PRAGMA busy_timeout=5000", CancellationToken.None)
    let! _ = learning.RecordFailureAsync(failure "Upgrade React" "Fix hydration in the header" "Text content mismatch" "npm install react@latest", CancellationToken.None)
    let! hits = learning.SearchFailuresAsync("why is the database locked", Some "p1", 5, CancellationToken.None)
    Assert.Equal(1, hits.Length)
    Assert.Equal("Raise SQLite busy timeout", hits.Head.Title)
    let! byAttempt = learning.SearchFailuresAsync("busy_timeout", None, 5, CancellationToken.None)
    Assert.Equal(1, byAttempt.Length)
    let! otherProject = learning.SearchFailuresAsync("database locked", Some "p2", 5, CancellationToken.None)
    Assert.Empty(otherProject)
}

let private workflow evidence : WorkflowRecord =
    { Id = 0L; ProjectId = "p1"; Title = "Cache builds"; Description = "d"; Plan = "p"; Result = "r"; Tags = []; Verified = true; Evidence = evidence; CreatedAt = DateTimeOffset.UtcNow }

[<Fact>]
let ``workflows are only verified when evidence is given`` () : Task = task {
    let store, _ = mkStore ()
    let learning = store :> ILearningStore
    let! unproven = learning.RecordWorkflowAsync(workflow "  ", CancellationToken.None)
    Assert.False(unproven.Verified)
    let! proven = learning.RecordWorkflowAsync(workflow "commit abc123, 60 tests pass", CancellationToken.None)
    Assert.True(proven.Verified)
    let! found = learning.SearchWorkflowsAsync("cache builds", Some "p1", 5, CancellationToken.None)
    let stored = found |> List.find (fun w -> w.Id = proven.Id)
    Assert.True(stored.Verified)
    Assert.Equal("commit abc123, 60 tests pass", stored.Evidence)
}

[<Fact>]
let ``v1 databases gain the evidence column and keep their workflows`` () : Task = task {
    let db = mkDbPath ()
    Directory.CreateDirectory(Path.GetDirectoryName db) |> ignore
    do
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <-
            "CREATE TABLE workflows (Id INTEGER PRIMARY KEY AUTOINCREMENT, ProjectId TEXT NOT NULL, Title TEXT NOT NULL, Description TEXT NOT NULL, Plan TEXT NOT NULL, Result TEXT NOT NULL, Tags TEXT NOT NULL, Verified INTEGER NOT NULL, CreatedAt TEXT NOT NULL);
             INSERT INTO workflows (ProjectId, Title, Description, Plan, Result, Tags, Verified, CreatedAt) VALUES ('p1', 'Old workflow', 'd', 'p', 'r', '[]', 1, '2026-01-01T00:00:00.0000000+00:00')"
        cmd.ExecuteNonQuery() |> ignore
    let learning = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient) :> ILearningStore
    let! found = learning.SearchWorkflowsAsync("old workflow", Some "p1", 5, CancellationToken.None)
    Assert.Equal("Old workflow", found.Head.Title)
    Assert.False(found.Head.Verified)
}

[<Fact>]
let ``failure can be linked to the workflow that solved it`` () : Task = task {
    let store, _ = mkStore ()
    let learning = store :> ILearningStore
    let! failure = learning.RecordFailureAsync(failure "Database locked" "Fix locked database" "SQLITE_BUSY: database is locked" "PRAGMA busy_timeout=5000", CancellationToken.None)
    Assert.True(failure.ResolvedByWorkflowId.IsNone)
    let! wf = learning.RecordWorkflowAsync(workflow "tests pass", CancellationToken.None)
    let! linked = learning.LinkFailureToWorkflowAsync(failure.Id, wf.Id, CancellationToken.None)
    Assert.True(linked)
    let! loaded = learning.GetFailureAsync(failure.Id, CancellationToken.None)
    Assert.Equal(Some wf.Id, loaded.Value.ResolvedByWorkflowId)
    let! loadedWorkflow = learning.GetWorkflowAsync(wf.Id, CancellationToken.None)
    Assert.Equal("Cache builds", loadedWorkflow.Value.Title)
    let! searched = learning.SearchFailuresAsync("database locked", Some "p1", 5, CancellationToken.None)
    Assert.Equal(Some wf.Id, searched.Head.ResolvedByWorkflowId)
    let! listed = learning.ListFailuresAsync(Some "p1", 5, CancellationToken.None)
    Assert.Equal(Some wf.Id, listed.Head.ResolvedByWorkflowId)
    let! missing = learning.LinkFailureToWorkflowAsync(999L, wf.Id, CancellationToken.None)
    Assert.False(missing)
    let! otherProject = learning.RecordWorkflowAsync({ workflow "tests pass" with Id = 0L; ProjectId = "p2"; Title = "Other project" }, CancellationToken.None)
    let! crossProject = learning.LinkFailureToWorkflowAsync(failure.Id, otherProject.Id, CancellationToken.None)
    Assert.False(crossProject)
    let! unchanged = learning.GetFailureAsync(failure.Id, CancellationToken.None)
    Assert.Equal(Some wf.Id, unchanged.Value.ResolvedByWorkflowId)
}

[<Fact>]
let ``v2 databases gain the failure link column and keep their failures`` () : Task = task {
    let db = mkDbPath ()
    Directory.CreateDirectory(Path.GetDirectoryName db) |> ignore
    do
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <-
            "CREATE TABLE workflows (Id INTEGER PRIMARY KEY AUTOINCREMENT, ProjectId TEXT NOT NULL, Title TEXT NOT NULL, Description TEXT NOT NULL, Plan TEXT NOT NULL, Result TEXT NOT NULL, Tags TEXT NOT NULL, Verified INTEGER NOT NULL, Evidence TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL);
             CREATE TABLE failures (Id INTEGER PRIMARY KEY AUTOINCREMENT, ProjectId TEXT NOT NULL, Title TEXT NOT NULL, Description TEXT NOT NULL, Error TEXT NOT NULL, Attempt TEXT NOT NULL, CreatedAt TEXT NOT NULL);
             INSERT INTO failures (ProjectId, Title, Description, Error, Attempt, CreatedAt) VALUES ('p1', 'Old failure', 'd', 'e', 'a', '2026-01-01T00:00:00.0000000+00:00')"
        cmd.ExecuteNonQuery() |> ignore
    let learning = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient) :> ILearningStore
    let! found = learning.ListFailuresAsync(Some "p1", 5, CancellationToken.None)
    Assert.Equal(1, found.Length)
    Assert.Equal("Old failure", found.Head.Title)
    Assert.True(found.Head.ResolvedByWorkflowId.IsNone)
    let! wf = learning.RecordWorkflowAsync(workflow "tests pass", CancellationToken.None)
    let! linked = learning.LinkFailureToWorkflowAsync(found.Head.Id, wf.Id, CancellationToken.None)
    Assert.True(linked)
    let! reloaded = learning.GetFailureAsync(found.Head.Id, CancellationToken.None)
    Assert.Equal(Some wf.Id, reloaded.Value.ResolvedByWorkflowId)
}

[<Fact>]
let ``secrets are redacted before memories, workflows, failures and audit events are stored`` () : Task = task {
    let store, _ = mkStore ()
    let memoryStore = store :> IMemoryStore
    let learning = store :> ILearningStore
    let audit = store :> IAuditLog
    let secret = "sk-proj-1234567890abcdefXYZ"
    let m = { memory "p1" "note" "Deploy key" ("OPENAI_API_KEY=" + secret) with Content = "OPENAI_API_KEY=" + secret }
    let! savedMemory = memoryStore.StoreAsync(m, CancellationToken.None)
    Assert.DoesNotContain(secret, savedMemory.Content)
    Assert.Contains("OPENAI_API_KEY=[REDACTED]", savedMemory.Content)
    let! got = memoryStore.GetAsync(savedMemory.Id, CancellationToken.None)
    Assert.DoesNotContain(secret, got.Value.Content)

    let! savedWorkflow =
        learning.RecordWorkflowAsync(
            { workflow "ran with token ghp_1234567890abcdefghij1234567890" with
                Plan = "Use Authorization: Bearer abcdef1234567890" },
            CancellationToken.None)
    Assert.True(savedWorkflow.Verified)
    Assert.DoesNotContain("ghp_", savedWorkflow.Evidence)
    Assert.DoesNotContain("abcdef1234567890", savedWorkflow.Plan)

    let! savedFailure =
        learning.RecordFailureAsync(
            { failure "Auth failed" "Call API" "password=hunter2" "curl --token=supersecret123" with
                Title = "Failed with " + secret },
            CancellationToken.None)
    Assert.DoesNotContain(secret, savedFailure.Title)
    Assert.DoesNotContain("hunter2", savedFailure.Error)
    Assert.DoesNotContain("supersecret123", savedFailure.Attempt)

    let evt = { Timestamp = DateTimeOffset.UtcNow; Actor = "tester"; Action = "test.action"; Resource = "/tmp/x"; Outcome = "ok"; Detail = "Authorization: Bearer abcdef1234567890" }
    do! audit.WriteAsync(evt, CancellationToken.None)
    let! events = audit.ListAsync(1, CancellationToken.None)
    Assert.DoesNotContain("abcdef1234567890", events.Head.Detail)
}

[<Fact>]
let ``local neural embedder finds reworded failures and workflows`` () : Task = task {
    let store, db = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let learning = store :> ILearningStore
    let! _ = learning.RecordFailureAsync(failure "Raise SQLite busy timeout" "Fix locked database" "SQLITE_BUSY: database is locked when writers overlap" "PRAGMA busy_timeout=5000", CancellationToken.None)
    let! _ = learning.RecordFailureAsync(failure "Upgrade React" "Fix hydration in the header" "Text content mismatch" "npm install react@latest", CancellationToken.None)
    let! failures = learning.SearchFailuresAsync("why can't sqlite write concurrently", Some "p1", 5, CancellationToken.None)
    Assert.NotEmpty failures
    Assert.Equal("Raise SQLite busy timeout", failures.Head.Title)

    let! firstWorkflow =
        learning.RecordWorkflowAsync(
            { workflow "tests pass" with
                Title = "Enable WAL mode"
                Description = "Make SQLite concurrent writes work"
                Plan = "Set journal_mode=WAL and busy_timeout"
                Result = "Readers and writers no longer block each other"
                Tags = [ "sqlite" ]
                Evidence = "12 tests pass" },
            CancellationToken.None)
    let! _ =
        learning.RecordWorkflowAsync(
            { workflow "tests pass" with
                Title = "Add dark mode toggle"
                Description = "Theme switching in the settings UI"
                Plan = "Add CSS variables and persist the preference"
                Result = "Toggle shipped"
                Tags = [ "ui" ]
                Evidence = "manual check" },
            CancellationToken.None)
    let! workflows = learning.SearchWorkflowsAsync("sqlite database writer lock", Some "p1", 5, CancellationToken.None)
    Assert.NotEmpty workflows
    Assert.Equal(firstWorkflow.Id, workflows.Head.Id)
    do
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "UPDATE workflows SET Embedding = NULL WHERE Id = $id"
        cmd.Parameters.AddWithValue("$id", firstWorkflow.Id) |> ignore
        cmd.ExecuteNonQuery() |> ignore
    let! refound = learning.SearchWorkflowsAsync("sqlite database writer lock", Some "p1", 5, CancellationToken.None)
    Assert.NotEmpty refound
    do
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "SELECT Embedding FROM workflows WHERE Id = $id"
        cmd.Parameters.AddWithValue("$id", firstWorkflow.Id) |> ignore
        use reader = cmd.ExecuteReader()
        Assert.True(reader.Read())
        Assert.False(reader.IsDBNull 0)
}

[<Fact>]
let ``failures stored before embeddings existed are still searched by meaning`` () : Task = task {
    let store, db = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let learning = store :> ILearningStore
    let! stored = learning.RecordFailureAsync(failure "Raise SQLite busy timeout" "Fix locked database" "SQLITE_BUSY: database is locked when writers overlap" "PRAGMA busy_timeout=5000", CancellationToken.None)
    do
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "UPDATE failures SET Embedding = NULL WHERE Id = $id"
        cmd.Parameters.AddWithValue("$id", stored.Id) |> ignore
        cmd.ExecuteNonQuery() |> ignore
    let! hits = learning.SearchFailuresAsync("why can't sqlite write concurrently", Some "p1", 5, CancellationToken.None)
    Assert.NotEmpty hits
    Assert.Equal(stored.Id, hits.Head.Id)
    do
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "SELECT Embedding FROM failures WHERE Id = $id"
        cmd.Parameters.AddWithValue("$id", stored.Id) |> ignore
        use reader = cmd.ExecuteReader()
        Assert.True(reader.Read())
        Assert.False(reader.IsDBNull 0)
}

[<Fact>]
let ``failures and workflows can be deleted and workflow deletion clears links`` () : Task = task {
    let store, _ = mkStore ()
    let learning = store :> ILearningStore
    let! failure = learning.RecordFailureAsync(failure "To delete" "d" "e" "a", CancellationToken.None)
    let! savedWorkflow = learning.RecordWorkflowAsync(workflow "tests pass", CancellationToken.None)
    let! linked = learning.LinkFailureToWorkflowAsync(failure.Id, savedWorkflow.Id, CancellationToken.None)
    Assert.True(linked)
    let! deletedWorkflow = learning.DeleteWorkflowAsync(savedWorkflow.Id, CancellationToken.None)
    Assert.True(deletedWorkflow)
    let! workflowAfter = learning.GetWorkflowAsync(savedWorkflow.Id, CancellationToken.None)
    Assert.True(workflowAfter.IsNone)
    let! failureAfter = learning.GetFailureAsync(failure.Id, CancellationToken.None)
    Assert.True(failureAfter.IsSome)
    Assert.Equal(None, failureAfter.Value.ResolvedByWorkflowId)
    let! deletedFailure = learning.DeleteFailureAsync(failure.Id, CancellationToken.None)
    Assert.True(deletedFailure)
    let! failureGone = learning.GetFailureAsync(failure.Id, CancellationToken.None)
    Assert.True(failureGone.IsNone)
    let! deletedAgain = learning.DeleteFailureAsync(failure.Id, CancellationToken.None)
    Assert.False(deletedAgain)
}

[<Fact>]
let ``project stats count memories, repeats, links and verified workflows`` () : Task = task {
    let store, _ = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let memoryStore = store :> IMemoryStore
    let learning = store :> ILearningStore
    let statsStore = store :> IStatsStore
    let! _ = memoryStore.StoreAsync(memory "p1" "note" "Meeting note" "Keep this note visible.", CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p1" "project-index" "src/a.fs" "module A", CancellationToken.None)
    let! first = learning.RecordFailureAsync(failure "Raise SQLite busy timeout" "Fix locked database" "SQLITE_BUSY: database is locked" "PRAGMA busy_timeout=5000", CancellationToken.None)
    let! _ = learning.RecordFailureAsync(failure "Raise SQLite busy timeout" "Fix locked database" "SQLITE_BUSY: database is locked" "PRAGMA busy_timeout=5000", CancellationToken.None)
    let! _ = learning.RecordFailureAsync(failure "Upgrade React" "Fix hydration in the header" "Text content mismatch" "npm install react@latest", CancellationToken.None)
    let! proven = learning.RecordWorkflowAsync(workflow "tests pass", CancellationToken.None)
    let! _ = learning.RecordWorkflowAsync(workflow "  ", CancellationToken.None)
    let! linked = learning.LinkFailureToWorkflowAsync(first.Id, proven.Id, CancellationToken.None)
    Assert.True(linked)
    let! stats = statsStore.GetProjectStatsAsync(Some "p1", None, CancellationToken.None)
    Assert.Equal(Some "p1", stats.ProjectId)
    Assert.Equal(None, stats.Since)
    Assert.Equal(2, stats.Memories)
    Assert.Equal(1, stats.Notes)
    Assert.Equal(1, stats.IndexEntries)
    Assert.Equal(3, stats.Failures)
    Assert.Equal(1, stats.RepeatedFailures)
    Assert.InRange(stats.RepeatRate, 0.32, 0.34)
    Assert.Equal(1, stats.LinkedFailures)
    Assert.Equal(2, stats.Workflows)
    Assert.Equal(1, stats.VerifiedWorkflows)
    let! all = statsStore.GetProjectStatsAsync(None, None, CancellationToken.None)
    Assert.Equal(None, all.ProjectId)
    Assert.Equal(3, all.Failures)
}

[<Fact>]
let ``project stats can be limited to a recent time window`` () : Task = task {
    let store, _ = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let memoryStore = store :> IMemoryStore
    let learning = store :> ILearningStore
    let statsStore = store :> IStatsStore
    let now = DateTimeOffset.UtcNow
    let! _ = memoryStore.StoreAsync({ memory "p1" "note" "Old note" "old" with CreatedAt = now.AddDays(-10.0) }, CancellationToken.None)
    let! _ = memoryStore.StoreAsync(memory "p1" "note" "New note" "new", CancellationToken.None)
    let! _ = learning.RecordFailureAsync({ failure "Old failure" "d" "e" "a" with CreatedAt = now.AddDays(-10.0) }, CancellationToken.None)
    let! _ = learning.RecordFailureAsync(failure "New failure" "d" "e" "a", CancellationToken.None)
    let! _ = learning.RecordWorkflowAsync({ workflow "tests pass" with CreatedAt = now.AddDays(-10.0) }, CancellationToken.None)
    let since = now.AddDays(-1.0)
    let! recent = statsStore.GetProjectStatsAsync(Some "p1", Some since, CancellationToken.None)
    Assert.Equal(Some since, recent.Since)
    Assert.Equal(1, recent.Memories)
    Assert.Equal(1, recent.Failures)
    Assert.Equal(0, recent.Workflows)
    let! all = statsStore.GetProjectStatsAsync(Some "p1", None, CancellationToken.None)
    Assert.Equal(2, all.Memories)
    Assert.Equal(2, all.Failures)
    Assert.Equal(1, all.Workflows)
}

/// A failure as the Claude Code hook records it.
let private captured (command: string) (error: string) =
    failure ("Command failed: " + command) "Shell command failed in /home/dev/projects/shop (Claude Code Bash)" error command

[<Fact>]
let ``a failure in the window that repeats an older one counts as repeated`` () : Task = task {
    let store, _ = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let learning = store :> ILearningStore
    let now = DateTimeOffset.UtcNow
    let record daysAgo = learning.RecordFailureAsync({ failure "Raise SQLite busy timeout" "Fix locked database" "database is locked" "PRAGMA busy_timeout=5000" with CreatedAt = now.AddDays(-daysAgo) }, CancellationToken.None)
    // The newer one is stored first: age decides, not the order of recording.
    let! _ = record 1.0
    let! _ = record 20.0
    let! recent = (store :> IStatsStore).GetProjectStatsAsync(Some "p1", Some (now.AddDays(-7.0)), CancellationToken.None)
    Assert.Equal(1, recent.Failures)
    Assert.Equal(1, recent.RepeatedFailures)
    let! older = (store :> IStatsStore).GetProjectStatsAsync(Some "p1", None, CancellationToken.None)
    Assert.Equal(2, older.Failures)
    Assert.Equal(1, older.RepeatedFailures)
}

[<Fact>]
let ``unrelated captured commands are not repeats but the same command is`` () : Task = task {
    let store, _ = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let learning = store :> ILearningStore
    let repeats () = task {
        let! stats = (store :> IStatsStore).GetProjectStatsAsync(Some "p1", None, CancellationToken.None)
        return stats.RepeatedFailures
    }
    for command, error in
        [ "npm test", "Exit code 1\nFAIL src/login.test.js expected 200 got 401"
          "npm run lint", "Exit code 1\nsrc/cart.js 12:3 error no-unused-vars"
          "cargo build", "Exit code 101\nerror[E0382]: borrow of moved value"
          "ls /nope", "Exit code 2\nNo such file or directory"
          "git push", "Exit code 1\nrejected non-fast-forward"
          "python app.py", "Exit code 1\nModuleNotFoundError: No module named flask" ] do
        let! _ = learning.RecordFailureAsync(captured command error, CancellationToken.None)
        ()
    let! unrelated = repeats ()
    Assert.Equal(0, unrelated)
    let! _ = learning.RecordFailureAsync(captured "npm test" "Exit code 1\nFAIL src/login.test.js expected 200 got 403", CancellationToken.None)
    let! again = repeats ()
    Assert.Equal(1, again)
}

[<Fact>]
let ``opening a version 5 database recomputes embeddings of captured failures only`` () : Task = task {
    let db = mkDbPath ()
    let openStore () = SqliteMemoryStore(db, LocalEmbeddingClient() :> IEmbeddingClient)
    let learning = openStore () :> ILearningStore
    let! _ = learning.RecordFailureAsync(captured "npm test" "FAIL src/login.test.js", CancellationToken.None)
    let! _ = learning.RecordFailureAsync(failure "Upgrade React" "Fix hydration" "Text content mismatch" "npm install react@latest", CancellationToken.None)
    let execute (sql: string) =
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <- sql
        cmd.ExecuteScalar()
    execute "UPDATE schema_meta SET Value = '5' WHERE Key = 'version'" |> ignore
    let reopened = openStore ()
    do! (reopened :> IMemoryStore).InitializeAsync(CancellationToken.None)
    Assert.Equal(1L, Convert.ToInt64(execute "SELECT COUNT(*) FROM failures WHERE Embedding IS NULL AND Title LIKE 'Command failed: %'"))
    Assert.Equal(1L, Convert.ToInt64(execute "SELECT COUNT(*) FROM failures WHERE Embedding IS NOT NULL"))
    let! stats = (reopened :> IStatsStore).GetProjectStatsAsync(Some "p1", None, CancellationToken.None)
    Assert.Equal(2, stats.Failures)
    Assert.Equal(0L, Convert.ToInt64(execute "SELECT COUNT(*) FROM failures WHERE Embedding IS NULL"))
}

[<Fact>]
let ``concurrent writers wait instead of failing with database locked`` () : Task = task {
    let db = mkDbPath ()
    let first = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient)
    let second = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient)
    (first :> IMemoryStore).InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
    let writes =
        [ for i in 1 .. 20 ->
            task {
                let target = if i % 2 = 0 then first :> ILearningStore else second :> ILearningStore
                let! _ = target.RecordFailureAsync(failure (sprintf "Concurrent failure %d" i) "d" "e" "a", CancellationToken.None)
                return ()
            } ]
    let! _ = Task.WhenAll(writes)
    let! all = (first :> ILearningStore).ListFailuresAsync(Some "p1", 100, CancellationToken.None)
    Assert.Equal(20, all.Length)
}

[<Fact>]
let ``project stats compare timestamps in UTC`` () : Task = task {
    let store, _ = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let learning = store :> ILearningStore
    let statsStore = store :> IStatsStore
    let instant = DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero)
    let storedWithOffset = instant.ToOffset(TimeSpan.FromHours(-8.0))
    let! _ = learning.RecordFailureAsync({ failure "Offset failure" "d" "e" "a" with CreatedAt = storedWithOffset }, CancellationToken.None)
    let! stats = statsStore.GetProjectStatsAsync(Some "p1", Some (instant.AddHours(-6.0)), CancellationToken.None)
    Assert.Equal(1, stats.Failures)
}

[<Fact>]
let ``store creates query indexes and records schema version 6`` () : Task = task {
    let store, db = mkStore ()
    do! (store :> IMemoryStore).InitializeAsync(CancellationToken.None)
    do
        use conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db)
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "SELECT name FROM sqlite_master WHERE type = 'index'"
        use reader = cmd.ExecuteReader()
        let indexes = ResizeArray<string>()
        while reader.Read() do indexes.Add(reader.GetString 0)
        for expected in [ "ix_memories_created"; "ix_failures_project"; "ix_failures_created"; "ix_workflows_project"; "ix_workflows_created" ] do
            Assert.Contains(expected, indexes)
        use versionCmd = conn.CreateCommand()
        versionCmd.CommandText <- "SELECT Value FROM schema_meta WHERE Key = 'version'"
        Assert.Equal("6", Convert.ToString(versionCmd.ExecuteScalar()))
}

[<Fact>]
let ``backup copies the database including recent writes`` () : Task = task {
    let store, db = mkStoreWith (LocalEmbeddingClient() :> IEmbeddingClient)
    let memoryStore = store :> IMemoryStore
    let learning = store :> ILearningStore
    let! _ = memoryStore.StoreAsync(memory "p1" "note" "Backup note" "This must be in the backup.", CancellationToken.None)
    let! _ = learning.RecordFailureAsync(failure "Backup failure" "d" "e" "a", CancellationToken.None)
    let backupPath = Path.Combine(Path.GetDirectoryName db, "backup-" + Guid.NewGuid().ToString("N") + ".db")
    do! (store :> IBackupStore).BackupToAsync(backupPath, CancellationToken.None)
    let copy = SqliteMemoryStore(backupPath, LocalEmbeddingClient() :> IEmbeddingClient)
    let! notes = (copy :> IMemoryStore).RecentAsync(Some "p1", 10, CancellationToken.None)
    Assert.Equal(1, notes.Length)
    Assert.Equal("Backup note", notes.Head.Title)
    let! failures = (copy :> ILearningStore).ListFailuresAsync(Some "p1", 10, CancellationToken.None)
    Assert.Equal(1, failures.Length)
    let! ex = Assert.ThrowsAsync<InvalidOperationException>(fun () -> (store :> IBackupStore).BackupToAsync(db, CancellationToken.None))
    Assert.Contains("different", ex.Message)
}

[<Fact>]
let ``query tokens drop filler words unless nothing else is left`` () =
    Assert.Equal<string list>([ "users"; "log" ], Text.queryTokens "how do users log in")
    Assert.Equal<string list>([ "how"; "do"; "we" ], Text.queryTokens "how do we")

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

module Samay.Core.Tests.MemoryToolsTests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory
open Samay.Agent

[<Fact>]
let ``agent memory tools record failures, workflows and links`` () : Task = task {
    let dir = Path.Combine(Path.GetTempPath(), "samay-tools-" + Guid.NewGuid().ToString("N"))
    let store = SqliteMemoryStore(Path.Combine(dir, "samay.db"), HashEmbedder() :> IEmbeddingClient)
    let memory = store :> IMemoryStore
    let learning = store :> ILearningStore
    let tools = MemoryTools.create memory learning
    let find name = tools |> List.find (fun t -> t.Schema.Name = name)
    let ctx = {
        ProjectId = "p1"
        WorkingDirectory = dir
        AllowWrite = false
        AllowShell = false
        CancellationToken = CancellationToken.None
    }
    let! failure =
        (find "failure_record").ExecuteAsync(
            Map.ofList [ "title", "Database locked"; "error", "SQLITE_BUSY"; "attempt", "sqlite3 migrate" ],
            ctx)
    Assert.False(failure.IsError)
    let! failures = learning.ListFailuresAsync(Some "p1", 10, CancellationToken.None)
    Assert.Equal(1, failures.Length)
    let failureId = failures.Head.Id
    let! workflow =
        (find "workflow_record").ExecuteAsync(
            Map.ofList [
                "title", "Enable WAL"
                "plan", "Set WAL mode and busy_timeout"
                "result", "Concurrent writes work"
                "evidence", "tests pass"
                "resolves_failure_id", string failureId
            ],
            ctx)
    Assert.False(workflow.IsError)
    Assert.Contains("linked failure", workflow.Output)
    let! linked = learning.GetFailureAsync(failureId, CancellationToken.None)
    Assert.True(linked.Value.ResolvedByWorkflowId.IsSome)
    let! search = (find "failure_search").ExecuteAsync(Map.ofList [ "query", "database locked" ], ctx)
    Assert.False(search.IsError)
    Assert.Contains("Solved by workflow", search.Output)
    let! badLink = (find "failure_link").ExecuteAsync(Map.ofList [ "failure_id", "999"; "workflow_id", "1" ], ctx)
    Assert.True(badLink.IsError)
}

[<Fact>]
let ``agent memory tools validate required arguments`` () : Task = task {
    let dir = Path.Combine(Path.GetTempPath(), "samay-tools-" + Guid.NewGuid().ToString("N"))
    let store = SqliteMemoryStore(Path.Combine(dir, "samay.db"), HashEmbedder() :> IEmbeddingClient)
    let tools = MemoryTools.create (store :> IMemoryStore) (store :> ILearningStore)
    let find name = tools |> List.find (fun t -> t.Schema.Name = name)
    let ctx = {
        ProjectId = "p1"
        WorkingDirectory = dir
        AllowWrite = false
        AllowShell = false
        CancellationToken = CancellationToken.None
    }
    let! failure = (find "failure_record").ExecuteAsync(Map.ofList [ "title", "missing error" ], ctx)
    Assert.True(failure.IsError)
    let! workflow = (find "workflow_record").ExecuteAsync(Map.ofList [ "title", "missing plan" ], ctx)
    Assert.True(workflow.IsError)
    let! link = (find "failure_link").ExecuteAsync(Map.ofList [ "failure_id", "0"; "workflow_id", "0" ], ctx)
    Assert.True(link.IsError)
}

[<Fact>]
let ``agent tools only link failures of their own project`` () : Task = task {
    let dir = Path.Combine(Path.GetTempPath(), "samay-tools-" + Guid.NewGuid().ToString("N"))
    let store = SqliteMemoryStore(Path.Combine(dir, "samay.db"), HashEmbedder() :> IEmbeddingClient)
    let learning = store :> ILearningStore
    let call project name args =
        (MemoryTools.create (store :> IMemoryStore) learning |> List.find (fun t -> t.Schema.Name = name)).ExecuteAsync(
            Map.ofList args,
            { ProjectId = project; WorkingDirectory = dir; AllowWrite = false; AllowShell = false; CancellationToken = CancellationToken.None })
    let! _ = call "p1" "failure_record" [ "title", "Locked"; "error", "SQLITE_BUSY" ]
    let! _ = call "p1" "workflow_record" [ "title", "Enable WAL"; "plan", "Set WAL mode" ]
    let link = [ "failure_id", "1"; "workflow_id", "1" ]
    let! other = call "p2" "failure_link" link
    Assert.True other.IsError
    let! own = call "p1" "failure_link" link
    Assert.False(own.IsError, own.Output)
}

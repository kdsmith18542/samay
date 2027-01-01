module Samay.Mcp.Tests.McpServerTests

open System
open System.IO
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory
open Samay.Mcp

let private mkServer () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-mcp-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    let store = SqliteMemoryStore(Path.Combine(dir, "samay.db"), HashEmbedder() :> IEmbeddingClient)
    let memory = store :> IMemoryStore
    memory.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
    McpServer(McpTools.create memory (store :> ILearningStore) (store :> IStatsStore))

let private runSession (server: McpServer) (lines: string list) : JsonNode[] =
    let input = new StringReader(String.concat "\n" lines + "\n")
    let output = new StringWriter()
    server.RunAsync(input, output, CancellationToken.None).GetAwaiter().GetResult()
    output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
    |> Array.map (fun line -> JsonNode.Parse(line))

let private toolText (node: JsonNode) : string =
    node.["result"].["content"].[0].["text"].GetValue<string>()

let private findId (responses: JsonNode[]) (id: int) =
    responses |> Array.find (fun n -> not (isNull n.["id"]) && n.["id"].GetValue<int>() = id)

[<Fact>]
let ``initialize, tools/list and tools/call roundtrip over stdio framing`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""
            """{"jsonrpc":"2.0","method":"notifications/initialized"}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"memory_store","arguments":{"projectId":"p1","title":"DB choice","content":"We use SQLite with WAL mode for the Brain store.","tags":"db,decision"}}}"""
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"memory_search","arguments":{"projectId":"p1","query":"which database does the brain use"}}}"""
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"workflow_record","arguments":{"projectId":"p1","title":"Add WAL mode","description":"Enable WAL for SQLite","plan":"Set journal_mode=WAL on init","result":"Concurrent reads work"}}}"""
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"project_context","arguments":{"projectId":"p1","query":"enable WAL for sqlite database"}}}"""
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"does_not_exist","arguments":{}}}"""
            """{"jsonrpc":"2.0","id":8,"method":"ping"}"""
        ]
    // 8 requests, 1 notification (no response)
    Assert.Equal(8, responses.Length)

    let initResp = findId responses 1
    Assert.Equal("2025-06-18", initResp.["result"].["protocolVersion"].GetValue<string>())
    Assert.Equal("samay", initResp.["result"].["serverInfo"].["name"].GetValue<string>())

    let listResp = findId responses 2
    let toolNames =
        listResp.["result"].["tools"].AsArray()
        |> Seq.map (fun t -> t.["name"].GetValue<string>())
        |> Set.ofSeq
    for expected in [ "memory_store"; "memory_search"; "memory_recent"; "memory_get"; "memory_delete"; "workflow_record"; "workflow_get"; "workflow_search"; "failure_record"; "failure_get"; "failure_search"; "failure_link"; "failures_list"; "project_context"; "project_stats" ] do
        Assert.Contains(expected, toolNames)

    let storeResp = findId responses 3
    Assert.False(storeResp.["result"].["isError"].GetValue<bool>())
    Assert.Contains("Stored memory", toolText storeResp)

    let searchResp = findId responses 4
    Assert.False(searchResp.["result"].["isError"].GetValue<bool>())
    Assert.Contains("DB choice", toolText searchResp)
    Assert.Contains("SQLite with WAL mode", toolText searchResp)

    let wfResp = findId responses 5
    Assert.False(wfResp.["result"].["isError"].GetValue<bool>())
    Assert.Contains("Recorded workflow", toolText wfResp)

    let ctxResp = findId responses 6
    let ctxText = toolText ctxResp
    Assert.Contains("## Project memory", ctxText)
    Assert.Contains("## Related workflows", ctxText)
    Assert.Contains("DB choice", ctxText)
    Assert.Contains("Add WAL mode", ctxText)

    let unknownResp = findId responses 7
    Assert.Equal(-32602, unknownResp.["error"].["code"].GetValue<int>())

    let pingResp = findId responses 8
    Assert.True(isNull pingResp.["error"])
    Assert.NotNull pingResp.["result"]

[<Fact>]
let ``invalid JSON receives a parse error and server keeps running`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            "this is not json"
            """{"jsonrpc":"2.0","id":10,"method":"ping"}"""
        ]
    Assert.Equal(2, responses.Length)
    Assert.Equal(-32700, responses.[0].["error"].["code"].GetValue<int>())
    Assert.True(isNull responses.[0].["id"])
    Assert.Equal(10, responses.[1].["id"].GetValue<int>())

[<Fact>]
let ``memory tool validation returns isError without crashing`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"memory_store","arguments":{"title":"missing content"}}}"""
        ]
    let resp = responses.[0]
    Assert.True(resp.["result"].["isError"].GetValue<bool>())
    Assert.Contains("requires", toolText resp)

[<Fact>]
let ``recorded failures surface in failure_search and project_context`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"p1","title":"Raise busy timeout","description":"Fix locked database","error":"SQLITE_BUSY database is locked","attempt":"PRAGMA busy_timeout=5000"}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"failure_search","arguments":{"projectId":"p1","query":"database is locked"}}}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"project_context","arguments":{"projectId":"p1","query":"fix the locked database"}}}"""
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"failure_search","arguments":{}}}"""
        ]
    Assert.Contains("Raise busy timeout", toolText (findId responses 2))
    let context = toolText (findId responses 3)
    Assert.Contains("## Known failed attempts", context)
    Assert.Contains("Raise busy timeout", context)
    Assert.True((findId responses 4).["result"].["isError"].GetValue<bool>())

[<Fact>]
let ``failure_link links a failure and failure_search shows the solving workflow`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"p1","title":"Database is locked","description":"Run migrations","error":"SQLITE_BUSY database is locked","attempt":"sqlite3 app.db migrate"}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"workflow_record","arguments":{"projectId":"p1","title":"Enable WAL and busy timeout","description":"Fix locked database","plan":"Set WAL mode","result":"PRAGMA busy_timeout=5000 fixed the lock","evidence":"12 tests pass"}}}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"failure_link","arguments":{"failureId":1,"workflowId":1}}}"""
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"failure_search","arguments":{"projectId":"p1","query":"database locked"}}}"""
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"failure_link","arguments":{"failureId":999,"workflowId":1}}}"""
        ]
    Assert.Contains("Linked failure #1 to workflow #1", toolText (findId responses 3))
    let search = toolText (findId responses 4)
    Assert.Contains("Solved by workflow #1", search)
    Assert.Contains("busy_timeout=5000", search)
    Assert.True((findId responses 5).["result"].["isError"].GetValue<bool>())

[<Fact>]
let ``workflow_record can link the failure it solved in the same call`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"p1","title":"Broken build","description":"Build failed","error":"error CS1002","attempt":"dotnet build"}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"workflow_record","arguments":{"projectId":"p1","title":"Fix missing semicolon","description":"Build fix","plan":"Add semicolon","result":"dotnet build passed","evidence":"dotnet build","resolvesFailureId":1}}}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"failures_list","arguments":{"projectId":"p1"}}}"""
        ]
    Assert.Contains("linked failure #1", toolText (findId responses 2))
    Assert.Contains("Solved by workflow #1", toolText (findId responses 3))

[<Fact>]
let ``memory_recent hides index entries unless includeIndex is true`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"memory_store","arguments":{"projectId":"p1","title":"Meeting note","content":"Keep this note visible."}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"memory_store","arguments":{"projectId":"p1","kind":"project-index","title":"src/main.fs","content":"module Main"}}}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"memory_recent","arguments":{"projectId":"p1"}}}"""
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"memory_recent","arguments":{"projectId":"p1","includeIndex":true}}}"""
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"memory_recent","arguments":{"projectId":"p1","kind":"project-index"}}}"""
        ]
    let defaultRecent = toolText (findId responses 3)
    Assert.Contains("Meeting note", defaultRecent)
    Assert.DoesNotContain("src/main.fs", defaultRecent)
    let withIndex = toolText (findId responses 4)
    Assert.Contains("Meeting note", withIndex)
    Assert.Contains("src/main.fs", withIndex)
    let onlyIndex = toolText (findId responses 5)
    Assert.Contains("src/main.fs", onlyIndex)
    Assert.DoesNotContain("Meeting note", onlyIndex)

[<Fact>]
let ``failure_get and workflow_get return records and failure_record can link a workflow`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"workflow_record","arguments":{"projectId":"p1","title":"Enable WAL","description":"Fix lock","plan":"Set WAL","result":"Concurrent reads work","evidence":"tests pass"}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"p1","title":"Database locked","description":"Run migration","error":"SQLITE_BUSY","attempt":"sqlite3 migrate","resolvedByWorkflowId":1}}}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"failure_get","arguments":{"id":1}}}"""
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"workflow_get","arguments":{"id":1}}}"""
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"failure_get","arguments":{"id":99}}}"""
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"workflow_get","arguments":{"id":99}}}"""
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"p1","title":"Bad link","description":"d","error":"e","attempt":"a","resolvedByWorkflowId":99}}}"""
        ]
    Assert.Contains("linked workflow #1", toolText (findId responses 2))
    let failure = toolText (findId responses 3)
    Assert.Contains("Database locked", failure)
    Assert.Contains("Solved by workflow #1", failure)
    Assert.Contains("Concurrent reads work", failure)
    Assert.Contains("Enable WAL", toolText (findId responses 4))
    Assert.True((findId responses 5).["result"].["isError"].GetValue<bool>())
    Assert.True((findId responses 6).["result"].["isError"].GetValue<bool>())
    Assert.True((findId responses 7).["result"].["isError"].GetValue<bool>())

[<Fact>]
let ``project_stats reports failure, repeat and workflow counts`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"p1","title":"Database locked","description":"Run migration","error":"SQLITE_BUSY","attempt":"sqlite3 migrate"}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"p1","title":"Database locked","description":"Run migration","error":"SQLITE_BUSY","attempt":"sqlite3 migrate"}}}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"workflow_record","arguments":{"projectId":"p1","title":"Enable WAL","description":"Fix lock","plan":"Set WAL","result":"Works","evidence":"tests pass"}}}"""
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"project_stats","arguments":{"projectId":"p1"}}}"""
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"project_stats","arguments":{}}}"""
        ]
    let stats = toolText (findId responses 4)
    Assert.Contains("project=p1", stats)
    Assert.Contains("failures=2", stats)
    Assert.Contains("repeated_failures=1", stats)
    Assert.Contains("workflows=1", stats)
    Assert.Contains("verified_workflows=1", stats)
    Assert.Contains("project=all", toolText (findId responses 5))

[<Fact>]
let ``workflow_record reports whether evidence made it verified`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"workflow_record","arguments":{"title":"t","description":"d","plan":"p","result":"r"}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"workflow_record","arguments":{"title":"t","description":"d","plan":"p","result":"r","evidence":"12 tests pass"}}}"""
        ]
    Assert.Contains("(unverified: no evidence given)", toolText (findId responses 1))
    Assert.Contains("(verified)", toolText (findId responses 2))

[<Fact>]
let ``bad values and malformed requests get an error and the server keeps running`` () =
    let server = mkServer ()
    let responses =
        runSession server [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"project_stats","arguments":{"since":"99999999999d"}}}"""
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"memory_store","arguments":{"title":"a","content":"b","importance":"NaN"}}}"""
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"memory_store","arguments":{"title":"a","content":"b","importance":1e999}}}"""
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"memory_store","arguments":{"title":"a","content":"x\ud800y"}}}"""
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"memory_store","name":"memory_store"}}"""
            """{"jsonrpc":"2.0","id":6,"id":7,"method":"ping"}"""
            """{"jsonrpc":"2.0","id":8,"method":"ping"}"""
        ]
    Assert.Equal(7, responses.Length)
    for id in 1 .. 4 do
        Assert.True((findId responses id).["result"].["isError"].GetValue<bool>())
    for index in [ 4; 5 ] do
        Assert.Equal(-32600, responses.[index].["error"].["code"].GetValue<int>())
    Assert.NotNull (findId responses 8).["result"]

[<Fact>]
let ``a tool that throws returns an error result`` () =
    let tool = {
        Schema = { Name = "broken"; Description = ""; Parameters = [] }
        Handler = fun _ _ -> raise (InvalidOperationException "database is locked")
    }
    let responses =
        runSession (McpServer([ tool ])) [
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"broken"}}"""
            """{"jsonrpc":"2.0","id":2,"method":"ping"}"""
        ]
    Assert.True(responses.[0].["result"].["isError"].GetValue<bool>())
    Assert.Equal("broken failed: database is locked", toolText responses.[0])
    Assert.NotNull (findId responses 2).["result"]

[<Fact>]
let ``a long session does not use up the stack`` () =
    let count = 50000
    let responses = runSession (mkServer ()) [ for id in 1 .. count -> sprintf """{"jsonrpc":"2.0","id":%d,"method":"ping"}""" id ]
    Assert.Equal(count, responses.Length)

// ---------------------------------------------------------------- servers limited to one project

/// A store with one memory, workflow and failure in each of the projects "alpha" and "beta".
let private twoProjects () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-mcp-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    let store = SqliteMemoryStore(Path.Combine(dir, "samay.db"), HashEmbedder() :> IEmbeddingClient)
    let ct = CancellationToken.None
    for project in [ "alpha"; "beta" ] do
        let text = project + "-text"
        (store :> IMemoryStore).StoreAsync(
            { Id = project + "-id"; ProjectId = project; Kind = "note"; Title = text; Content = text; Tags = []
              Importance = 0.5; CreatedAt = DateTimeOffset.UtcNow }, ct).Wait()
        (store :> ILearningStore).RecordWorkflowAsync(
            { Id = 0L; ProjectId = project; Title = text; Description = text; Plan = text; Result = text; Tags = []
              Verified = false; Evidence = ""; CreatedAt = DateTimeOffset.UtcNow }, ct).Wait()
        (store :> ILearningStore).RecordFailureAsync(
            { Id = 0L; ProjectId = project; Title = text; Description = text; Error = text; Attempt = text
              CreatedAt = DateTimeOffset.UtcNow; ResolvedByWorkflowId = None }, ct).Wait()
    store

let private betaTools (store: SqliteMemoryStore) =
    McpTools.createForProject "beta" (store :> IMemoryStore) (store :> ILearningStore) (store :> IStatsStore)

let private callTool (tools: McpTool list) (name: string) (args: (string * string) list) =
    (tools |> List.find (fun t -> t.Schema.Name = name)).Handler (Map.ofList args) CancellationToken.None

[<Fact>]
let ``a server limited to a project only shows that project`` () : Task = task {
    let tools = betaTools (twoProjects ())
    let query = [ "query", "alpha-text beta-text" ]
    for name, args in
        [ "memory_search", query; "memory_recent", []; "memory_recent", [ "includeIndex", "true" ]; "memory_recent", [ "kind", "note" ]
          "workflow_search", query; "failure_search", query; "failures_list", []; "project_context", query
          "memory_get", [ "id", "beta-id" ]; "workflow_get", [ "id", "2" ]; "failure_get", [ "id", "2" ] ] do
        let! result = callTool tools name args
        Assert.False(result.IsError, name)
        Assert.Contains("beta-text", result.Output)
        Assert.DoesNotContain("alpha", result.Output)
    let! stats = callTool tools "project_stats" []
    Assert.Contains("project=beta memories=1", stats.Output)
    for tool in tools do
        Assert.DoesNotContain(tool.Schema.Parameters, fun p -> p.Name = "projectId")
}

[<Fact>]
let ``a server limited to a project can't read, link or delete another project's records by id`` () : Task = task {
    let store = twoProjects ()
    let tools = betaTools store
    for name, args in
        [ "memory_get", [ "id", "alpha-id" ]; "workflow_get", [ "id", "1" ]; "failure_get", [ "id", "1" ]
          "failure_link", [ "failureId", "1"; "workflowId", "1" ]
          "failure_record", [ "title", "t"; "description", "d"; "error", "e"; "attempt", "a"; "resolvedByWorkflowId", "1" ] ] do
        let! result = callTool tools name args
        Assert.True(result.IsError, name)
        Assert.Contains("not found", result.Output)
        Assert.DoesNotContain("alpha-text", result.Output)
    let! deleted = callTool tools "memory_delete" [ "id", "alpha-id" ]
    Assert.Equal("Memory not found: alpha-id", deleted.Output)
    let! solving =
        callTool tools "workflow_record" [ "title", "t"; "description", "d"; "plan", "p"; "result", "r"; "resolvesFailureId", "1" ]
    Assert.Contains("was not linked", solving.Output)
    let! kept = (store :> IMemoryStore).GetAsync("alpha-id", CancellationToken.None)
    Assert.True kept.IsSome
    let! failure = (store :> ILearningStore).GetFailureAsync(1L, CancellationToken.None)
    Assert.True(failure.Value.ResolvedByWorkflowId.IsNone)
}

[<Fact>]
let ``a server limited to a project refuses another project's id and stores in its own`` () : Task = task {
    let store = twoProjects ()
    let tools = betaTools store
    for tool in McpTools.create (store :> IMemoryStore) (store :> ILearningStore) (store :> IStatsStore) do
        let! result = callTool tools tool.Schema.Name [ "projectId", "alpha"; "query", "alpha-text" ]
        Assert.True(result.IsError, tool.Schema.Name)
        Assert.Contains("only serves project 'beta'", result.Output)
    for projectId in [ []; [ "projectId", "" ]; [ "projectId", " beta " ] ] do
        let! stored = callTool tools "memory_store" ([ "title", "t"; "content", "c" ] @ projectId)
        Assert.Contains("project=beta", stored.Output)
    let! own = callTool tools "memory_delete" [ "id", "beta-id" ]
    Assert.Equal("Deleted memory beta-id", own.Output)
}

[<Fact>]
let ``project-limited stores keep other projects' records`` () : Task = task {
    let store = twoProjects ()
    let ct = CancellationToken.None
    let memory = ProjectScope.memory "beta" (store :> IMemoryStore)
    let learning = ProjectScope.learning "beta" (store :> ILearningStore)
    let! alpha = (store :> IMemoryStore).GetAsync("alpha-id", ct)
    let refused (work: unit -> Task) = Assert.ThrowsAsync<InvalidOperationException>(Func<Task>(work)) :> Task
    do! refused (fun () -> memory.StoreAsync(alpha.Value, ct))
    do! refused (fun () -> memory.StoreAsync({ alpha.Value with ProjectId = "beta" }, ct))
    do! refused (fun () -> memory.ApplyAsync([ { alpha.Value with ProjectId = "beta" } ], [], ct))
    do! memory.ApplyAsync([], [ "alpha-id"; "beta-id" ], ct)
    let! left = (store :> IMemoryStore).RecentAsync(None, 10, ct)
    Assert.Equal<string list>([ "alpha-id" ], left |> List.map (fun r -> r.Id))
    let! workflow = learning.DeleteWorkflowAsync(1L, ct)
    let! failure = learning.DeleteFailureAsync(1L, ct)
    Assert.False(workflow || failure)
    let! ownWorkflow = learning.DeleteWorkflowAsync(2L, ct)
    let! ownFailure = learning.DeleteFailureAsync(2L, ct)
    Assert.True(ownWorkflow && ownFailure)
}

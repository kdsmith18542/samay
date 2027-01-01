module Samay.Core.Tests.AgentLoopTests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Providers
open Samay.Tools

let private mkTempDir () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-core-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    dir

let private settings = { MaxSteps = 4; MaxContextChars = 4000; UseMemory = false }

let private mkDeps (llm: ILLMClient) (tools: ToolRegistry) (memory: IMemoryStore option) : AgentLoop.AgentLoopDeps =
    { Llm = llm; Tools = tools; Memory = memory; Learning = None; Audit = None; Settings = settings; Temperature = 0.2; MaxTokens = None }

let private mkRequest prompt dir maxSteps = {
    ProjectId = "test"
    Prompt = prompt
    MaxSteps = maxSteps
    UseMemory = true
    WorkingDirectory = Some dir
    AllowWrite = false
    AllowShell = false
}

[<Fact>]
let ``tryParseToolCall extracts tool name and arguments`` () =
    let text = """I'll read the file: {"tool":"fs_read","arguments":{"path":"README.md","max_bytes":"100"}}"""
    match AgentLoop.tryParseToolCall text with
    | Some call ->
        Assert.Equal("fs_read", call.Name)
        Assert.Equal("README.md", call.Arguments.["path"])
        Assert.Equal("100", call.Arguments.["max_bytes"])
    | None -> Assert.Fail("expected a tool call")

[<Fact>]
let ``tryParseToolCall returns None for plain text`` () =
    Assert.True((AgentLoop.tryParseToolCall "The answer is 42.").IsNone)
    Assert.True((AgentLoop.tryParseToolCall """{"key":"value"}""").IsNone)
    Assert.True((AgentLoop.tryParseToolCall "").IsNone)

[<Fact>]
let ``agent loop executes tool calls then returns the final answer`` () : Task = task {
    let dir = mkTempDir ()
    File.WriteAllText(Path.Combine(dir, "hello.txt"), "hello world")
    let llm = MockLlmClient.Script [ """{"tool":"fs_read","arguments":{"path":"hello.txt"}}"""; "The file says hello world." ]
    let tools = ToolRegistry(DefaultTools.forPolicy false false)
    let mutable steps : AgentStep list = []
    let! result = AgentLoop.runAsync (mkDeps llm tools None) (mkRequest "read hello.txt" dir 4) (fun s -> steps <- steps @ [ s ]) CancellationToken.None
    Assert.True(result.Succeeded)
    Assert.Equal("The file says hello world.", result.Answer)
    Assert.True(steps |> List.exists (function AgentStep.ToolInvoked ("fs_read", _) -> true | _ -> false))
    Assert.True(steps |> List.exists (function AgentStep.ToolCompleted ("fs_read", output, false) when output.Contains("hello world") -> true | _ -> false))
    Assert.True(steps |> List.exists (function AgentStep.Final _ -> true | _ -> false))
}

[<Fact>]
let ``agent loop reports failure when max steps are exhausted`` () : Task = task {
    let dir = mkTempDir ()
    File.WriteAllText(Path.Combine(dir, "a.txt"), "a")
    let llm = MockLlmClient.Script [ """{"tool":"fs_list","arguments":{}}""" ]
    let tools = ToolRegistry(DefaultTools.forPolicy false false)
    let! result = AgentLoop.runAsync (mkDeps llm tools None) (mkRequest "loop forever" dir 2) ignore CancellationToken.None
    Assert.False(result.Succeeded)
    Assert.True(result.Error.IsSome)
    Assert.Contains("maximum steps", result.Error.Value)
}

[<Fact>]
let ``unknown tools return an error to the model and the loop recovers`` () : Task = task {
    let dir = mkTempDir ()
    let unknownCall = "{\"tool\":\"does_not_exist\",\"arguments\":{}}"
    let llm = MockLlmClient.Script [ unknownCall; "recovered" ]
    let tools = ToolRegistry.Empty
    let mutable sawError = false
    let onStep (s: AgentStep) =
        match s with
        | AgentStep.ToolCompleted ("does_not_exist", output, true) when output.Contains("Unknown tool") -> sawError <- true
        | _ -> ()
    let! result = AgentLoop.runAsync (mkDeps llm tools None) (mkRequest "try something" dir 4) onStep CancellationToken.None
    Assert.True(result.Succeeded)
    Assert.Equal("recovered", result.Answer)
    Assert.True(sawError)
}

[<Fact>]
let ``agent loop injects relevant memory into the system prompt`` () : Task = task {
    let dir = mkTempDir ()
    let mutable captured : CompletionRequest option = None
    let llm = MockLlmClient(responder = fun req ->
        captured <- Some req
        "done")
    let hits = [
        { Record = { Id = "m1"; ProjectId = "test"; Kind = "decision"; Title = "Important architecture decision"; Content = "The Brain stores memories in SQLite."; Tags = []; Importance = 0.9; CreatedAt = DateTimeOffset.UtcNow }
          Score = 0.9; MatchedBy = "hybrid" }
    ]
    let memory = { new IMemoryStore with
                    member _.InitializeAsync(_) = Task.FromResult(())
                    member _.StoreAsync(record, _) = Task.FromResult record
                    member _.GetAsync(_, _) = Task.FromResult None
                    member _.SearchAsync(_, _) = Task.FromResult hits
                    member _.RecentAsync(_, _, _) = Task.FromResult []
                    member _.RecentExcludingKindsAsync(_, _, _, _) = Task.FromResult []
                    member _.RecentFilteredAsync(_, _, _, _, _) = Task.FromResult []
                    member _.DeleteAsync(_, _) = Task.FromResult false
                    member _.ListByKindAsync(_, _, _) = Task.FromResult []
                    member _.ApplyAsync(_, _, _) = Task.FromResult(()) }
    let tools = ToolRegistry.Empty
    let! result = AgentLoop.runAsync (mkDeps llm tools (Some memory)) (mkRequest "how does the brain store data?" dir 4) ignore CancellationToken.None
    Assert.True(result.Succeeded)
    let systemPrompt = captured.Value.Messages.Head.Content
    Assert.Contains("Important architecture decision", systemPrompt)
    Assert.Contains("Relevant project memory", systemPrompt)
}

[<Fact>]
let ``agent loop injects failed attempts and solved workflows into the system prompt`` () : Task = task {
    let dir = mkTempDir ()
    let mutable captured : CompletionRequest option = None
    let llm = MockLlmClient(responder = fun req ->
        captured <- Some req
        "done")
    let failure : FailureRecord =
        { Id = 1L
          ProjectId = "test"
          Title = "Raise SQLite busy timeout"
          Description = "Fix locked database"
          Error = "SQLITE_BUSY: database is locked"
          Attempt = "PRAGMA busy_timeout=5000"
          CreatedAt = DateTimeOffset.UtcNow
          ResolvedByWorkflowId = Some 7L }
    let workflow : WorkflowRecord =
        { Id = 7L
          ProjectId = "test"
          Title = "Enable WAL"
          Description = "Fix locked database"
          Plan = "Set journal_mode=WAL"
          Result = "Concurrent reads and writes work"
          Tags = [ "sqlite" ]
          Verified = true
          Evidence = "tests pass"
          CreatedAt = DateTimeOffset.UtcNow }
    let learning = { new ILearningStore with
                        member _.RecordWorkflowAsync(record, _) = Task.FromResult record
                        member _.SearchWorkflowsAsync(_, _, _, _) = Task.FromResult [ workflow ]
                        member _.GetWorkflowAsync(id, _) = Task.FromResult (if id = workflow.Id then Some workflow else None)
                        member _.RecordFailureAsync(record, _) = Task.FromResult record
                        member _.SearchFailuresAsync(_, _, _, _) = Task.FromResult [ failure ]
                        member _.ListFailuresAsync(_, _, _) = Task.FromResult [ failure ]
                        member _.GetFailureAsync(_, _) = Task.FromResult (Some failure)
                        member _.LinkFailureToWorkflowAsync(_, _, _) = Task.FromResult true
                        member _.DeleteWorkflowAsync(_, _) = Task.FromResult true
                        member _.DeleteFailureAsync(_, _) = Task.FromResult true }
    let deps = { mkDeps llm ToolRegistry.Empty None with Learning = Some learning }
    let! result = AgentLoop.runAsync deps (mkRequest "database locked" dir 4) ignore CancellationToken.None
    Assert.True(result.Succeeded)
    let systemPrompt = captured.Value.Messages.Head.Content
    Assert.Contains("Raise SQLite busy timeout", systemPrompt)
    Assert.Contains("SQLITE_BUSY", systemPrompt)
    Assert.Contains("Enable WAL", systemPrompt)
    Assert.Contains("Concurrent reads and writes work", systemPrompt)
}

[<Fact>]
let ``shell tool is blocked when context disallows shell`` () : Task = task {
    let dir = mkTempDir ()
    let tools = ToolRegistry(DefaultTools.all ())
    let ctx = { ProjectId = "t"; WorkingDirectory = dir; AllowWrite = false; AllowShell = false; CancellationToken = CancellationToken.None }
    let! result = tools.InvokeAsync("shell", Map.ofList [ "command", "echo hi" ], ctx)
    Assert.True(result.IsError)
    Assert.Contains("disabled by policy", result.Output)
}

[<Fact>]
let ``the agent asks the model with the configured temperature and longest answer`` () : Task = task {
    let config = Config.defaults ()
    for maxTokens, expected in [ Some 300, Some 300; Some 0, None; None, None ] do
        let mutable asked : CompletionRequest option = None
        let llm = MockLlmClient(responder = (fun request -> asked <- Some request; "done"))
        let store = Samay.Memory.SqliteMemoryStore(Path.Combine(mkTempDir (), "samay.db"), Samay.Memory.HashEmbedder())
        let configured = { config with Provider = { config.Provider with Temperature = 0.7; MaxTokens = maxTokens } }
        let agent = Samay.Agent.SamayAgent.createWith configured llm store store store (ToolRegistry [])
        let! result = agent.AskAsync("test", "hello")
        Assert.True(result.Succeeded)
        Assert.Equal(0.7, asked.Value.Temperature)
        Assert.Equal(expected, asked.Value.MaxTokens)
}

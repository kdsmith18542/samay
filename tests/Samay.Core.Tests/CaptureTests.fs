module Samay.Core.Tests.CaptureTests

open System
open System.IO
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory
open Samay.Agent

let private mkLearning () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-capture-" + Guid.NewGuid().ToString("N"))
    let store = SqliteMemoryStore(Path.Combine(dir, "samay.db"), HashEmbedder() :> IEmbeddingClient)
    store :> ILearningStore

let private capture learning projectId json =
    ClaudeCodeHooks.captureAsync learning projectId None json CancellationToken.None

[<Fact>]
let ``captures a failed Bash command from Claude Code`` () : Task = task {
    let learning = mkLearning ()
    let payload =
        """{"session_id":"s1","cwd":"/work/my-project","hook_event_name":"PostToolUseFailure","tool_name":"Bash","tool_input":{"command":"npm test"},"error":"Exit code 1\nFAIL src/app.test.ts","is_interrupt":false}"""
    let! result = capture learning None payload
    match result with
    | Ok (Some saved) ->
        Assert.Equal("my-project", saved.ProjectId)
        Assert.Contains("npm test", saved.Title)
        Assert.Contains("FAIL src/app.test.ts", saved.Error)
        Assert.Equal("npm test", saved.Attempt)
    | other -> failwithf "expected a recorded failure, got %A" other
}

[<Fact>]
let ``uses the explicit project id and redacts secrets before storing`` () : Task = task {
    let learning = mkLearning ()
    let payload =
        """{"cwd":"/work/ignored","hook_event_name":"PostToolUseFailure","tool_name":"Bash","tool_input":{"command":"curl -H \"Authorization: Bearer abcdef1234567890\" https://example.test"},"error":"OPENAI_API_KEY=sk-proj-1234567890abcdefXYZ"}"""
    let! result = capture learning (Some "chosen-project") payload
    match result with
    | Ok (Some saved) ->
        Assert.Equal("chosen-project", saved.ProjectId)
        Assert.DoesNotContain("abcdef1234567890", saved.Attempt)
        Assert.DoesNotContain("1234567890abcdefXYZ", saved.Error)
        Assert.Contains("[REDACTED]", saved.Error)
    | other -> failwithf "expected a recorded failure, got %A" other
}

[<Fact>]
let ``redacts before shortening the title, command and error`` () : Task = task {
    let learning = mkLearning ()
    let token = "ghp_" + String('Z', 36)
    let json = JsonObject()
    json.["cwd"] <- JsonValue.Create "/work/repo"
    json.["hook_event_name"] <- JsonValue.Create "PostToolUseFailure"
    json.["tool_name"] <- JsonValue.Create "Bash"
    let input = JsonObject()
    input.["command"] <- JsonValue.Create("echo " + String('x', 53) + " " + token + String('\n', 3882) + token)
    json.["tool_input"] <- input
    json.["error"] <- JsonValue.Create(String('y', 7980) + " " + token)
    let! result = capture learning None (json.ToJsonString())
    match result with
    | Ok (Some saved) ->
        for text in [ saved.Title; saved.Attempt; saved.Error ] do
            Assert.DoesNotContain("ZZZZ", text)
    | other -> failwithf "expected a recorded failure, got %A" other
}

[<Fact>]
let ``reads nonzero exit codes from PostToolUse responses`` () : Task = task {
    let learning = mkLearning ()
    let failed =
        """{"cwd":"/work/repo","hook_event_name":"PostToolUse","tool_name":"Bash","tool_input":{"command":"dotnet test"},"tool_response":{"stdout":"1 test failed","stderr":"boom","exit_code":1}}"""
    let! result = capture learning None failed
    match result with
    | Ok (Some saved) ->
        Assert.Contains("Exit code 1", saved.Error)
        Assert.Contains("boom", saved.Error)
    | other -> failwithf "expected a recorded failure, got %A" other

    let succeeded =
        """{"cwd":"/work/repo","hook_event_name":"PostToolUse","tool_name":"Bash","tool_input":{"command":"dotnet test"},"tool_response":{"stdout":"ok","exit_code":0}}"""
    let! ignored = capture learning None succeeded
    Assert.Equal(Ok None, ignored)
}

[<Fact>]
let ``ignores successful commands, other tools, interrupts and invalid JSON`` () : Task = task {
    let learning = mkLearning ()
    let success =
        """{"cwd":"/work/repo","hook_event_name":"PostToolUse","tool_name":"Bash","tool_input":{"command":"ls"},"tool_response":{"stdout":"README.md"}}"""
    let! a = capture learning None success
    Assert.Equal(Ok None, a)

    let otherTool =
        """{"cwd":"/work/repo","hook_event_name":"PostToolUseFailure","tool_name":"Read","tool_input":{"file_path":"missing"},"error":"not found"}"""
    let! b = capture learning None otherTool
    Assert.Equal(Ok None, b)

    let interrupted =
        """{"cwd":"/work/repo","hook_event_name":"PostToolUse","tool_name":"Bash","tool_input":{"command":"sleep 10"},"tool_response":{"interrupted":true,"exit_code":130}}"""
    let! c = capture learning None interrupted
    Assert.Equal(Ok None, c)

    let! d = capture learning None "not json"
    Assert.True(d.IsError)
}

[<Fact>]
let ``installs Claude Code hooks without touching existing settings and is idempotent`` () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-hooks-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    let path = Path.Combine(dir, "settings.json")
    File.WriteAllText(path, """{"theme":"dark","hooks":{"PostToolUse":[{"matcher":"Bash","hooks":[{"type":"command","command":"other-tool"}]}]}}""")
    match ClaudeCodeHooks.installClaudeHook path "samay hook claude" true with
    | Ok true -> ()
    | other -> failwithf "expected the hook to be installed, got %A" other
    let root = JsonNode.Parse(File.ReadAllText path) :?> JsonObject
    Assert.Equal("dark", root.["theme"].GetValue<string>())
    let hooks = root.["hooks"] :?> JsonObject
    Assert.Equal(2, hooks.["PostToolUse"].AsArray().Count)
    Assert.Equal(1, hooks.["PostToolUseFailure"].AsArray().Count)
    Assert.Equal(1, hooks.["UserPromptSubmit"].AsArray().Count)
    let textAfterFirst = File.ReadAllText path
    match ClaudeCodeHooks.installClaudeHook path "samay hook claude" true with
    | Ok false -> ()
    | other -> failwithf "expected no change on the second install, got %A" other
    Assert.Equal(textAfterFirst, File.ReadAllText path)
    Assert.True(ClaudeCodeHooks.isClaudeHookInstalled path "samay hook claude")
    match ClaudeCodeHooks.uninstallClaudeHook path "samay hook claude" with
    | Ok true -> ()
    | other -> failwithf "expected the hook to be removed, got %A" other
    Assert.False(ClaudeCodeHooks.isClaudeHookInstalled path "samay hook claude")
    let afterRemove = JsonNode.Parse(File.ReadAllText path) :?> JsonObject
    Assert.Equal("dark", afterRemove.["theme"].GetValue<string>())
    let remainingHooks = afterRemove.["hooks"] :?> JsonObject
    Assert.Equal(1, remainingHooks.["PostToolUse"].AsArray().Count)
    Assert.False(remainingHooks.ContainsKey "PostToolUseFailure")
    Assert.False(remainingHooks.ContainsKey "UserPromptSubmit")
    match ClaudeCodeHooks.uninstallClaudeHook path "samay hook claude" with
    | Ok false -> ()
    | other -> failwithf "expected no change on the second uninstall, got %A" other

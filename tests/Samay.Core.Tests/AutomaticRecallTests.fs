module Samay.Core.Tests.AutomaticRecallTests

open System
open System.Diagnostics
open System.IO
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory
open Samay.Agent

let private newFolder () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-auto-recall-" + Guid.NewGuid().ToString "N")
    Directory.CreateDirectory dir |> ignore
    dir

let private find config id folders prompt = AutomaticRecall.findAsync config id folders prompt CancellationToken.None

[<Fact>]
let ``recall uses the folder name as the project and can be turned off`` () : Task = task {
    let config = { Config.defaults () with DbPath = Path.Combine(newFolder (), "samay.db") }
    let learning = SqliteMemoryStore(config.DbPath, LocalEmbeddingClient()) :> ILearningStore
    let! _ =
        learning.RecordFailureAsync(
            { Id = 0L; ProjectId = "shop"; Title = "Docker build fails"; Description = "pip install step"
              Error = "No matching distribution found for torch"; Attempt = "docker build ."
              CreatedAt = DateTimeOffset.UtcNow; ResolvedByWorkflowId = None }, CancellationToken.None)
    let prompt = "the docker build fails at pip install"
    let! found = find config None [ "/work/shop/" ] prompt
    Assert.Contains("Docker build fails", found)
    let! windows = find config None [ @"C:\work\shop" ] prompt
    Assert.Equal(found, windows)
    let! given = find config (Some "shop") [ "/work/blog" ] prompt
    Assert.Equal(found, given)
    let! other = find config None [ "/work/blog" ] prompt
    Assert.Equal("", other)
    let! unrelated = find config None [ "/work/shop" ] "add a dark mode toggle"
    Assert.Equal("", unrelated)
    let! off = find { config with Recall = { config.Recall with Enabled = false } } None [ "/work/shop" ] prompt
    Assert.Equal("", off)
}

[<Fact>]
let ``recall finds a failure from a subfolder of the project`` () : Task = task {
    let project = Path.Combine(newFolder (), "shop")
    let subfolder = Path.Combine(project, "api")
    Directory.CreateDirectory subfolder |> ignore
    let config = { Config.defaults () with DbPath = Path.Combine(newFolder (), "samay.db") }
    let learning = SqliteMemoryStore(config.DbPath, LocalEmbeddingClient()) :> ILearningStore
    let event = JsonObject()
    event.["hook_event_name"] <- JsonValue.Create "PostToolUseFailure"
    event.["tool_name"] <- JsonValue.Create "Bash"
    event.["cwd"] <- JsonValue.Create subfolder
    event.["tool_input"] <- JsonNode.Parse """{"command":"docker build -t api ."}"""
    event.["error"] <- JsonValue.Create "Exit code 1\nERROR: No matching distribution found for torch"
    let capture projectId = ClaudeCodeHooks.captureAsync learning projectId (Some project) (event.ToJsonString()) CancellationToken.None
    match! capture None with
    | Ok (Some saved) -> Assert.Equal("shop", saved.ProjectId)
    | other -> Assert.Fail(sprintf "%A" other)
    let! found = find config None [ project ] "the docker build can't find torch"
    Assert.Contains("docker build -t api .", found)
    match! capture (Some "chosen") with
    | Ok (Some saved) -> Assert.Equal("chosen", saved.ProjectId)
    | other -> Assert.Fail(sprintf "%A" other)
}

[<Fact>]
let ``a slow or failing recall adds nothing`` () : Task = task {
    let limit = TimeSpan.FromMilliseconds 100.0
    let! failed = AutomaticRecall.withinAsync limit (fun _ -> failwith "broken")
    Assert.Equal("", failed)
    let watch = Stopwatch.StartNew()
    let! slow = AutomaticRecall.withinAsync limit (fun _ -> task {
        Thread.Sleep 3000
        return "late" })
    Assert.Equal("", slow)
    Assert.True(watch.ElapsedMilliseconds < 2000L)
    let! quick = AutomaticRecall.withinAsync (TimeSpan.FromSeconds 30.0) (fun _ -> Task.FromResult "note")
    Assert.Equal("note", quick)
}

[<Fact>]
let ``reads only prompt events as prompts`` () =
    Assert.Equal(
        Some ("fix the build", Some "/work/shop"),
        ClaudeCodeHooks.tryReadPrompt """{"hook_event_name":"UserPromptSubmit","cwd":"/work/shop","prompt":"fix the build"}""")
    Assert.Equal(None, ClaudeCodeHooks.tryReadPrompt """{"hook_event_name":"PostToolUse","prompt":"x"}""")
    Assert.Equal(None, ClaudeCodeHooks.tryReadPrompt "not json")

[<Fact>]
let ``formats notes as additional context for Claude Code`` () =
    let output = (JsonNode.Parse(AutomaticRecall.claudeCodeOutput "a \"note\"\né")).["hookSpecificOutput"]
    Assert.Equal("UserPromptSubmit", output.["hookEventName"].GetValue<string>())
    Assert.Equal("a \"note\"\né", output.["additionalContext"].GetValue<string>())

[<Fact>]
let ``installing without recall leaves only the capture hooks`` () =
    let path = Path.Combine(newFolder (), "settings.json")
    File.WriteAllText(path, """{"hooks":{"UserPromptSubmit":[{"hooks":[{"type":"command","command":"other-tool"}]}]}}""")
    let command = "samay hook claude"
    Assert.Equal(Ok true, ClaudeCodeHooks.installClaudeHook path command true)
    Assert.True(ClaudeCodeHooks.isClaudeRecallInstalled path command)
    Assert.Equal(Ok true, ClaudeCodeHooks.installClaudeHook path command false)
    Assert.False(ClaudeCodeHooks.isClaudeRecallInstalled path command)
    Assert.True(ClaudeCodeHooks.isClaudeHookInstalled path command)
    Assert.Contains("other-tool", File.ReadAllText path)
    Assert.Equal(Ok false, ClaudeCodeHooks.installClaudeHook path command false)

[<Fact>]
let ``installs, updates and removes the OpenCode plugin, and leaves other files alone`` () =
    let dir = Path.Combine(newFolder (), "plugins")
    let path = Path.Combine(dir, OpenCodePlugin.fileName)
    Assert.False(OpenCodePlugin.isInstalled dir)
    Assert.Equal(Ok false, OpenCodePlugin.uninstall dir)
    Assert.Equal(Ok true, OpenCodePlugin.install dir "samay")
    Assert.Equal(Ok false, OpenCodePlugin.install dir "samay")
    Assert.Equal(Ok true, OpenCodePlugin.install dir @"C:\tools\samay.exe")
    Assert.Contains("""const SAMAY = "C:\\tools\\samay.exe" """.Trim(), File.ReadAllText path)
    Assert.True(OpenCodePlugin.isInstalled dir)
    Assert.Equal(Ok true, OpenCodePlugin.uninstall dir)
    Assert.False(File.Exists path)
    File.WriteAllText(path, "export default {}")
    Assert.True((OpenCodePlugin.install dir "samay").IsError)
    Assert.True((OpenCodePlugin.uninstall dir).IsError)
    Assert.Equal("export default {}", File.ReadAllText path)

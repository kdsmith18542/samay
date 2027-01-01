module Samay.Cli.Program

open System
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Samay.Core
open Samay.Memory
open Samay.Agent
open Samay.Mcp

let private printUsage () =
    printfn """Samay — local memory of what failed and what was proven to work

Usage:
  samay <command> [options]

Commands:
  mcp        Run the MCP memory server over stdio (Claude Code, OpenCode, Cline)
  ask        Run the toolkit agent on a prompt
  memory     Manage project memory: add | search | recent | get | delete
  index      Index a project into the Brain: index [--project <dir>] [--project-id <id>]
  workflows  Recorded workflows: search <query> | record | get <id> | delete <id>
  failures   Failed attempts: search <query> | list | record | get <id> | delete <id> | link <failure-id> --workflow <workflow-id>
  stats      Summarize memories, failures, repeated failures and workflows: stats [--project-id <id>] [--since 7d|2027-01-01]
  backup     Back up the SQLite database consistently: backup <path>
  recall     Print the past failures and workflows that fit a prompt: recall <prompt> [--project <dir>]
  hook       Capture and recall for coding agents: hook install|uninstall|status claude|opencode
  doctor     Validate configuration and storage
  init       Write a default config file, unless there is one
  version    Print version

Common options:
  --config <path>      Config JSON file (default ~/.samay/config.json or $SAMAY_CONFIG)
  --data-dir <path>    Override data directory ($SAMAY_DATA_DIR)
  --db <path>          Override SQLite database path ($SAMAY_DB_PATH)
  --project-id <id>    Project identifier (default 'default' or directory name)
  --json               Print JSON output where supported
  --include-index      Include indexed files and chunks in memory recent
  --since <when>       Stats window: a date like 2027-01-01 or a duration like 7d
  --settings <path>    Claude Code settings file for hook install (default ~/.claude/settings.json)
  --hook-command <cmd> Command stored in Claude Code hooks (default 'samay hook claude'), or the program the
                       OpenCode plugin runs (default 'samay')
  --no-recall          Install only the capture hooks for Claude Code
  --plugins-dir <dir>  OpenCode plugin folder (default ~/.config/opencode/plugins)

MCP options:
  --project <dir>      Serve only the project named after this folder: samay mcp --project .
  --project-id <id>    Serve only this project (default: all projects)

Ask options:
  --project <dir>      Working directory for the agent (default: current directory)
  --max-steps <n>      Maximum tool-call steps
  --mock               Use the deterministic mock provider (offline smoke test)

Tool permissions (ask):
  --allow-write        Allow agent file writes (off by default)
  --allow-shell        Allow agent shell commands (off by default)

Environment:
  SAMAY_DATA_DIR, SAMAY_DB_PATH, SAMAY_CONFIG, SAMAY_OFFLINE,
  SAMAY_PROVIDER_KIND, SAMAY_BASE_URL, SAMAY_MODEL, SAMAY_API_KEY,
  SAMAY_EMBEDDINGS_URL, SAMAY_EMBEDDINGS_MODEL, SAMAY_EMBEDDINGS_API_KEY,
  SAMAY_ALLOW_WRITE, SAMAY_ALLOW_SHELL, SAMAY_MAX_STEPS,
  SAMAY_RECALL, SAMAY_RECALL_MAX_CHARS
"""

type private ParsedArgs = {
    Flags: Map<string, string list>
    Positionals: string list
}

let private parseArgs (argv: string[]) : ParsedArgs =
    let valueFlags =
        set [
            "--config"; "--data-dir"; "--db"; "--project"; "--project-id"; "--max-steps"
            "--kind"; "--tags"; "--limit"; "--importance"; "--evidence"
            "--title"; "--description"; "--plan"; "--result"; "--error"; "--attempt"
            "--query"; "--content"; "--max-files"; "--workflow"; "--resolves-failure"; "--settings"
            "--since"; "--hook-command"; "--resolved-by-workflow"; "--plugins-dir"
        ]
    let boolFlags =
        set [
            "--mock"; "--json"; "--help"; "-h"; "--version"; "--verified"; "--no-verify"
            "--allow-write"; "--allow-shell"; "--offline"; "--include-index"; "--no-recall"
        ]
    let flags = System.Collections.Generic.Dictionary<string, ResizeArray<string>>()
    let positionals = ResizeArray<string>()
    let addFlag name value =
        match flags.TryGetValue name with
        | true, list -> list.Add value
        | _ ->
            let l = ResizeArray<string>()
            l.Add value
            flags.[name] <- l
    let mutable i = 0
    while i < argv.Length do
        let token = argv.[i]
        if token.StartsWith("--") && token.Contains("=") then
            let idx = token.IndexOf('=')
            addFlag (token.Substring(0, idx)) (token.Substring(idx + 1))
            i <- i + 1
        elif valueFlags.Contains token then
            if i + 1 < argv.Length then
                addFlag token argv.[i + 1]
                i <- i + 2
            else
                failwithf "Option %s requires a value" token
        elif boolFlags.Contains token || (token.StartsWith("-") && token.Length <= 2) then
            addFlag token ""
            i <- i + 1
        elif token.StartsWith("--") then
            addFlag token ""
            i <- i + 1
        else
            positionals.Add token
            i <- i + 1
    {
        Flags = flags |> Seq.map (fun kv -> kv.Key, List.ofSeq kv.Value) |> Map.ofSeq
        Positionals = List.ofSeq positionals
    }

let private hasFlag name (p: ParsedArgs) = Map.containsKey name p.Flags
let private flagOpt name (p: ParsedArgs) = Map.tryFind name p.Flags |> Option.bind List.tryLast
let private flagInt name (p: ParsedArgs) =
    flagOpt name p
    |> Option.bind (fun s -> match Int32.TryParse s with | true, n -> Some n | _ -> None)
let private flagFloat name (p: ParsedArgs) =
    flagOpt name p
    |> Option.bind (fun s -> match Double.TryParse(s, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture) with | true, v -> Some v | _ -> None)
let private parseId (s: string) =
    match Int64.TryParse(s.Trim()) with
    | true, n when n > 0L -> Some n
    | _ -> None

let private splitTags (s: string) =
    s.Split([| ','; ';' |], StringSplitOptions.RemoveEmptyEntries)
    |> Array.map (fun x -> x.Trim())
    |> Array.filter (fun x -> x <> "")
    |> List.ofArray

let private loadConfig (p: ParsedArgs) : SamayConfig =
    let baseCfg = Config.load (flagOpt "--config" p)
    let cfg =
        match flagOpt "--data-dir" p with
        | Some dir -> { baseCfg with DataDir = dir; DbPath = Path.Combine(dir, "samay.db") }
        | None -> baseCfg
    let cfg =
        match flagOpt "--db" p with
        | Some db -> { cfg with DbPath = db }
        | None -> cfg
    let cfg =
        if hasFlag "--mock" p then
            { cfg with
                Offline = true
                Provider = { cfg.Provider with Kind = "mock"; Model = "mock"; ApiKey = None; BaseUrl = "http://localhost:8080/v1" } }
        elif hasFlag "--offline" p then
            { cfg with Offline = true }
        else cfg
    cfg

let private projectIdOrDefault (p: ParsedArgs) =
    match flagOpt "--project-id" p with
    | Some id when not (String.IsNullOrWhiteSpace id) -> id.Trim()
    | _ -> "default"

let private printResultJson (value: obj) =
    printfn "%s" (JsonSerializer.Serialize(value, Config.jsonOptions))

// ---------------------------------------------------------------- mcp

/// The project that `samay mcp` is limited to: --project-id, or the name of the --project folder. None means all projects.
let private mcpProject (p: ParsedArgs) : string option =
    match flagOpt "--project-id" p, flagOpt "--project" p with
    | Some id, _ when String.IsNullOrWhiteSpace id -> failwith "--project-id requires a value"
    | Some id, _ -> Some (id.Trim())
    | None, Some dir when not (Directory.Exists dir) -> failwithf "Project directory not found: %s" dir
    | None, Some dir ->
        let name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath dir))
        if String.IsNullOrWhiteSpace name then failwithf "%s has no folder name to use as the project. Use --project-id." dir
        Some name
    | None, None -> None

let private runMcp (p: ParsedArgs) : Task<int> = task {
    try
        let project = mcpProject p
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let memory = store :> IMemoryStore
        let learning = store :> ILearningStore
        let stats = store :> IStatsStore
        let tools =
            match project with
            | Some id -> McpTools.createForProject id memory learning stats
            | None -> McpTools.create memory learning stats
        let server = McpServer(tools, serverName = "samay", serverVersion = "0.1.0")
        eprintfn "Samay MCP server ready (db=%s, tools=%d, project=%s)" config.DbPath tools.Length (defaultArg project "all")
        do! server.RunStdioAsync()
        return 0
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

// ---------------------------------------------------------------- hook

/// Piped input as UTF-8, whatever the console's encoding is. Typed input keeps the console's encoding.
let private readStdin () =
    if Console.IsInputRedirected then
        use reader = new StreamReader(Console.OpenStandardInput(), Text.UTF8Encoding false)
        reader.ReadToEnd()
    else Console.In.ReadToEnd()

/// The folder a Claude Code session started in. It stays the same when a command changes the working directory.
let private claudeProjectDir () = Option.ofObj (Environment.GetEnvironmentVariable "CLAUDE_PROJECT_DIR")

/// Claude Code adds the output to the prompt. It is empty when nothing fits, and also when recall fails or is slow.
let private runHookPrompt (p: ParsedArgs) (prompt: string) (cwd: string option) : Task<int> = task {
    let! text =
        AutomaticRecall.withinAsync AutomaticRecall.timeLimit (fun ct -> task {
            let folders = List.choose id [ claudeProjectDir (); cwd ]
            return! AutomaticRecall.findAsync (loadConfig p) (flagOpt "--project-id" p) folders prompt ct
        })
    if text <> "" then printfn "%s" (AutomaticRecall.claudeCodeOutput text)
    return 0
}

let private runHookFailure (p: ParsedArgs) (payload: string) : Task<int> = task {
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let learning = store :> ILearningStore
        let projectId =
            flagOpt "--project-id" p
            |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
            |> Option.map (fun s -> s.Trim())
        let! result = ClaudeCodeHooks.captureAsync learning projectId (claudeProjectDir ()) payload CancellationToken.None
        match result with
        | Ok (Some saved) ->
            if hasFlag "--json" p then printResultJson (box saved)
            return 0
        | Ok None -> return 0
        | Error message ->
            eprintfn "Hook error: %s" message
            return 1
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

let private runHookClaude (p: ParsedArgs) : Task<int> = task {
    let payload = readStdin ()
    match ClaudeCodeHooks.tryReadPrompt payload with
    | Some (prompt, cwd) -> return! runHookPrompt p prompt cwd
    | None -> return! runHookFailure p payload
}

let private hookCommand (p: ParsedArgs) =
    flagOpt "--hook-command" p
    |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
    |> Option.defaultValue "samay hook claude"

let private installClaudeHook (p: ParsedArgs) : int =
    let settingsPath =
        flagOpt "--settings" p
        |> Option.defaultValue (ClaudeCodeHooks.defaultSettingsPath ())
        |> Path.GetFullPath
    match ClaudeCodeHooks.installClaudeHook settingsPath (hookCommand p) (not (hasFlag "--no-recall" p)) with
    | Ok true ->
        printfn "Installed Claude Code hooks in %s" settingsPath
        0
    | Ok false ->
        printfn "Claude Code hooks are already installed in %s" settingsPath
        0
    | Error message ->
        eprintfn "Error: %s" message
        1

let private uninstallClaudeHook (p: ParsedArgs) : int =
    let settingsPath =
        flagOpt "--settings" p
        |> Option.defaultValue (ClaudeCodeHooks.defaultSettingsPath ())
        |> Path.GetFullPath
    match ClaudeCodeHooks.uninstallClaudeHook settingsPath (hookCommand p) with
    | Ok true ->
        printfn "Removed Claude Code hooks from %s" settingsPath
        0
    | Ok false ->
        printfn "No Claude Code hooks found in %s" settingsPath
        0
    | Error message ->
        eprintfn "Error: %s" message
        1

let private statusClaudeHook (p: ParsedArgs) : int =
    let settingsPath =
        flagOpt "--settings" p
        |> Option.defaultValue (ClaudeCodeHooks.defaultSettingsPath ())
        |> Path.GetFullPath
    if ClaudeCodeHooks.isClaudeHookInstalled settingsPath (hookCommand p) then
        printfn "Claude Code hooks are installed in %s" settingsPath
        printfn "Automatic recall: %s"
            (if ClaudeCodeHooks.isClaudeRecallInstalled settingsPath (hookCommand p) then "installed"
             else "not installed (run: samay hook install claude)")
        0
    else
        printfn "Claude Code hooks are not installed in %s" settingsPath
        1

let private pluginsDir (p: ParsedArgs) =
    flagOpt "--plugins-dir" p |> Option.defaultValue (OpenCodePlugin.defaultPluginsDir ()) |> Path.GetFullPath

let private installOpenCodePlugin (p: ParsedArgs) : int =
    let dir = pluginsDir p
    let program = flagOpt "--hook-command" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)) |> Option.defaultValue "samay"
    match OpenCodePlugin.install dir program with
    | Ok true ->
        printfn "Installed the OpenCode plugin in %s" dir
        0
    | Ok false ->
        printfn "The OpenCode plugin is already installed in %s" dir
        0
    | Error message ->
        eprintfn "Error: %s" message
        1

let private uninstallOpenCodePlugin (p: ParsedArgs) : int =
    let dir = pluginsDir p
    match OpenCodePlugin.uninstall dir with
    | Ok true ->
        printfn "Removed the OpenCode plugin from %s" dir
        0
    | Ok false ->
        printfn "No OpenCode plugin found in %s" dir
        0
    | Error message ->
        eprintfn "Error: %s" message
        1

let private statusOpenCodePlugin (p: ParsedArgs) : int =
    let dir = pluginsDir p
    let installed = OpenCodePlugin.isInstalled dir
    printfn "The OpenCode plugin is %s in %s" (if installed then "installed" else "not installed") dir
    if installed then 0 else 1

let private runHook (p: ParsedArgs) : Task<int> = task {
    let sub = p.Positionals |> List.tryHead |> Option.defaultValue ""
    let rest = if p.Positionals.IsEmpty then [] else p.Positionals.Tail
    match sub, rest with
    | "claude", "install" :: _ | "install", "claude" :: _ -> return installClaudeHook p
    | "claude", "uninstall" :: _ | "uninstall", "claude" :: _ -> return uninstallClaudeHook p
    | "claude", "status" :: _ | "status", "claude" :: _ -> return statusClaudeHook p
    | "claude", _ -> return! runHookClaude p
    | "install", "opencode" :: _ -> return installOpenCodePlugin p
    | "uninstall", "opencode" :: _ -> return uninstallOpenCodePlugin p
    | "status", "opencode" :: _ -> return statusOpenCodePlugin p
    | _ ->
        eprintfn "Usage: samay hook claude | samay hook install|uninstall|status claude [--no-recall] [--settings <path>] [--hook-command <cmd>] | samay hook install|uninstall|status opencode [--plugins-dir <dir>] [--hook-command <program>]"
        return 2
}

// ---------------------------------------------------------------- recall

/// Print what is added to a prompt. The OpenCode plugin runs this with the prompt on stdin.
let private runRecall (p: ParsedArgs) : Task<int> = task {
    try
        let prompt = if p.Positionals.IsEmpty then readStdin () else String.concat " " p.Positionals
        let folder = flagOpt "--project" p |> Option.defaultValue (Directory.GetCurrentDirectory()) |> Path.GetFullPath
        let config = loadConfig p
        let! text = AutomaticRecall.findAsync config (flagOpt "--project-id" p) [ folder ] prompt CancellationToken.None
        if text <> "" then printf "%s\n" text
        elif not config.Recall.Enabled then eprintfn "Automatic recall is turned off."
        else eprintfn "No past failures or workflows fit this prompt."
        return 0
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

// ---------------------------------------------------------------- ask

let private runAsk (p: ParsedArgs) : Task<int> = task {
    let prompt = String.concat " " p.Positionals
    if String.IsNullOrWhiteSpace prompt then
        eprintfn "Usage: samay ask <prompt> [--project <dir>] [--project-id <id>] [--max-steps <n>] [--mock]"
        return 2
    else
        try
            let config = loadConfig p
            let config =
                { config with
                    Tools =
                        { AllowWrite = config.Tools.AllowWrite || hasFlag "--allow-write" p
                          AllowShell = config.Tools.AllowShell || hasFlag "--allow-shell" p } }
            let cwd =
                flagOpt "--project" p
                |> Option.map (fun d -> Path.GetFullPath d)
                |> Option.defaultValue (Directory.GetCurrentDirectory())
            let projectId =
                match flagOpt "--project-id" p with
                | Some id when not (String.IsNullOrWhiteSpace id) -> id.Trim()
                | _ ->
                    let name = Path.GetFileName(cwd.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    if String.IsNullOrWhiteSpace name then "default" else name
            let agent = SamayAgent.create config
            let request = {
                ProjectId = projectId
                Prompt = prompt
                MaxSteps = flagInt "--max-steps" p |> Option.defaultValue config.Agent.MaxSteps
                UseMemory = config.Agent.UseMemory
                WorkingDirectory = Some cwd
                AllowWrite = config.Tools.AllowWrite
                AllowShell = config.Tools.AllowShell
            }
            let onStep (step: AgentStep) =
                match step with
                | AgentStep.ToolInvoked (name, args) -> eprintfn "-> tool %s %A" name args
                | AgentStep.ToolCompleted (name, output, isError) -> eprintfn "<- %s %s (%d chars)" name (if isError then "error" else "ok") output.Length
                | _ -> ()
            let! result = agent.RunAsync(request, onStep, CancellationToken.None)
            if hasFlag "--json" p then
                printResultJson (box result)
            elif result.Succeeded then
                printfn "%s" result.Answer
            else
                eprintfn "Agent failed: %s" (result.Error |> Option.defaultValue "unknown error")
            return if result.Succeeded then 0 else 1
        with ex ->
            eprintfn "Error: %s" ex.Message
            return 1
}

// ---------------------------------------------------------------- memory

let private addMemory (p: ParsedArgs) (memory: IMemoryStore) (rest: string list) : Task<int> = task {
    let title = match List.tryItem 0 rest with Some t -> t | None -> flagOpt "--title" p |> Option.defaultValue ""
    let content = match List.tryItem 1 rest with Some c -> c | None -> flagOpt "--content" p |> Option.defaultValue ""
    if String.IsNullOrWhiteSpace title || String.IsNullOrWhiteSpace content then
        eprintfn "Usage: samay memory add \"<title>\" \"<content>\" [--project-id <id>] [--kind <kind>] [--tags a,b]"
        return 2
    else
        let record = {
            Id = Guid.NewGuid().ToString("N")
            ProjectId = projectIdOrDefault p
            Kind = flagOpt "--kind" p |> Option.defaultValue "note"
            Title = title
            Content = content
            Tags = flagOpt "--tags" p |> Option.map splitTags |> Option.defaultValue []
            Importance = flagFloat "--importance" p |> Option.defaultValue 0.5
            CreatedAt = DateTimeOffset.UtcNow
        }
        let! stored = memory.StoreAsync(record, CancellationToken.None)
        if hasFlag "--json" p then printResultJson (box stored)
        else printfn "Stored memory %s (%s)" stored.Id stored.Title
        return 0
}

let private searchMemory (p: ParsedArgs) (memory: IMemoryStore) (rest: string list) : Task<int> = task {
    let query = match String.concat " " rest with | "" -> flagOpt "--query" p |> Option.defaultValue "" | q -> q
    if String.IsNullOrWhiteSpace query then
        eprintfn "Usage: samay memory search <query> [--project-id <id>] [--kind <kind>] [--limit <n>]"
        return 2
    else
        let queryObj = {
            Query = query
            ProjectId = flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
            Kind = flagOpt "--kind" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
            Limit = flagInt "--limit" p |> Option.defaultValue 8
        }
        let! hits = memory.SearchAsync(queryObj, CancellationToken.None)
        if hasFlag "--json" p then printResultJson (box hits)
        else printfn "%s" (Formatting.formatMemoryHits hits)
        return 0
}

let private recentMemories (p: ParsedArgs) (memory: IMemoryStore) : Task<int> = task {
    let projectId = flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
    let kind = flagOpt "--kind" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)) |> Option.map (fun s -> s.Trim())
    let limit = flagInt "--limit" p |> Option.defaultValue 10
    let! records =
        match kind with
        | Some selected -> memory.RecentFilteredAsync(projectId, Some selected, [], limit, CancellationToken.None)
        | None when hasFlag "--include-index" p -> memory.RecentAsync(projectId, limit, CancellationToken.None)
        | None -> memory.RecentExcludingKindsAsync(projectId, MemoryKinds.indexKinds, limit, CancellationToken.None)
    if hasFlag "--json" p then printResultJson (box records)
    elif records.IsEmpty then printfn "No memories stored yet."
    else printfn "%s" (records |> List.map Formatting.formatMemoryRecord |> String.concat "\n\n")
    return 0
}

let private runMemory (p: ParsedArgs) : Task<int> = task {
    let sub = p.Positionals |> List.tryHead |> Option.defaultValue ""
    let rest = if p.Positionals.IsEmpty then [] else p.Positionals.Tail
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let memory = store :> IMemoryStore
        let learning = store :> ILearningStore
        match sub with
        | "add" ->
            return! addMemory p memory rest
        | "search" ->
            return! searchMemory p memory rest
        | "recent" ->
            return! recentMemories p memory
        | "get" ->
            match List.tryHead rest with
            | None ->
                eprintfn "Usage: samay memory get <id>"
                return 2
            | Some id ->
                let! record = memory.GetAsync(id, CancellationToken.None)
                match record with
                | Some r ->
                    if hasFlag "--json" p then printResultJson (box r)
                    else printfn "%s" (Formatting.formatMemoryRecord r)
                    return 0
                | None ->
                    eprintfn "Memory not found: %s" id
                    return 1
        | "delete" ->
            match List.tryHead rest with
            | None ->
                eprintfn "Usage: samay memory delete <id>"
                return 2
            | Some id ->
                let! deleted = memory.DeleteAsync(id, CancellationToken.None)
                if deleted then printfn "Deleted memory %s" id else printfn "Memory not found: %s" id
                return (if deleted then 0 else 1)
        | _ ->
            eprintfn "Usage: samay memory <add|search|recent|get|delete> ..."
            return 2
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

// ---------------------------------------------------------------- workflows / failures

/// A workflow can only solve a failure of its own project.
let private checkFailureToLink (learning: ILearningStore) (projectId: string) (failureId: int64 option) : Task<Result<unit, string>> = task {
    match failureId with
    | None -> return Ok ()
    | Some id ->
        let! failure = learning.GetFailureAsync(id, CancellationToken.None)
        return
            match failure with
            | None -> Error (sprintf "Failure #%d not found" id)
            | Some f when f.ProjectId <> projectId ->
                Error (sprintf "Failure #%d belongs to project '%s', not '%s'" id f.ProjectId projectId)
            | Some _ -> Ok ()
}

let private saveWorkflow (p: ParsedArgs) (learning: ILearningStore) (wf: WorkflowRecord) (resolvesFailureId: int64 option) : Task<int> = task {
    let! saved = learning.RecordWorkflowAsync(wf, CancellationToken.None)
    let status = if saved.Verified then "verified" else "unverified"
    match resolvesFailureId with
    | Some failureId ->
        let! linked = learning.LinkFailureToWorkflowAsync(failureId, saved.Id, CancellationToken.None)
        if hasFlag "--json" p then printResultJson (box saved)
        elif linked then
            printfn "Recorded workflow #%d (%s): %s and linked failure #%d" saved.Id status saved.Title failureId
        else
            eprintfn "Workflow #%d recorded, but failure #%d could not be linked" saved.Id failureId
        return (if linked then 0 else 1)
    | None ->
        if hasFlag "--json" p then printResultJson (box saved)
        else printfn "Recorded workflow #%d (%s): %s" saved.Id status saved.Title
        return 0
}

let private workflowFromOptions (p: ParsedArgs) (title: string) (plan: string) : WorkflowRecord =
    {
        Id = 0L
        ProjectId = projectIdOrDefault p
        Title = title
        Description = flagOpt "--description" p |> Option.defaultValue ""
        Plan = plan
        Result = flagOpt "--result" p |> Option.defaultValue ""
        Tags = flagOpt "--tags" p |> Option.map splitTags |> Option.defaultValue []
        Verified = not (hasFlag "--no-verify" p)
        Evidence = flagOpt "--evidence" p |> Option.defaultValue ""
        CreatedAt = DateTimeOffset.UtcNow
    }

let private recordWorkflow (p: ParsedArgs) (learning: ILearningStore) : Task<int> = task {
    let title = flagOpt "--title" p |> Option.defaultValue ""
    let plan = flagOpt "--plan" p |> Option.defaultValue ""
    let failureIdResult =
        match flagOpt "--resolves-failure" p with
        | None -> Ok None
        | Some s ->
            match parseId s with
            | Some id -> Ok (Some id)
            | None -> Error "--resolves-failure requires a positive failure id"
    if String.IsNullOrWhiteSpace title || String.IsNullOrWhiteSpace plan then
        eprintfn "Usage: samay workflows record --title <t> --description <d> --plan <p> --result <r> [--evidence <proof>] [--tags a,b] [--project-id <id>] [--resolves-failure <id>] [--no-verify]"
        return 2
    else
        match failureIdResult with
        | Error message ->
            eprintfn "Error: %s" message
            return 2
        | Ok resolvesFailureId ->
            let wf = workflowFromOptions p title plan
            let! precheck = checkFailureToLink learning wf.ProjectId resolvesFailureId
            match precheck with
            | Error message ->
                eprintfn "Error: %s" message
                return 1
            | Ok () ->
                return! saveWorkflow p learning wf resolvesFailureId
}

let private runWorkflows (p: ParsedArgs) : Task<int> = task {
    let sub = p.Positionals |> List.tryHead |> Option.defaultValue ""
    let rest = if p.Positionals.IsEmpty then [] else p.Positionals.Tail
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let learning = store :> ILearningStore
        match sub with
        | "search" | "" ->
            let query = String.concat " " rest
            let! items =
                learning.SearchWorkflowsAsync(
                    query,
                    flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)),
                    flagInt "--limit" p |> Option.defaultValue 5,
                    CancellationToken.None)
            if hasFlag "--json" p then printResultJson (box items)
            else printfn "%s" (Formatting.formatWorkflows items)
            return 0
        | "get" ->
            match rest |> List.tryHead |> Option.bind parseId with
            | None ->
                eprintfn "Usage: samay workflows get <id> [--json]"
                return 2
            | Some id ->
                let! item = learning.GetWorkflowAsync(id, CancellationToken.None)
                match item with
                | Some workflow ->
                    if hasFlag "--json" p then printResultJson (box workflow)
                    else printfn "%s" (Formatting.formatWorkflow workflow)
                    return 0
                | None ->
                    eprintfn "Workflow not found: %d" id
                    return 1
        | "delete" ->
            match rest |> List.tryHead |> Option.bind parseId with
            | None ->
                eprintfn "Usage: samay workflows delete <id>"
                return 2
            | Some id ->
                let! deleted = learning.DeleteWorkflowAsync(id, CancellationToken.None)
                if deleted then printfn "Deleted workflow #%d" id else printfn "Workflow not found: %d" id
                return (if deleted then 0 else 1)
        | "record" ->
            return! recordWorkflow p learning
        | _ ->
            eprintfn "Usage: samay workflows <search|record|get|delete> ..."
            return 2
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

let private recordFailure (p: ParsedArgs) (learning: ILearningStore) : Task<int> = task {
    let title = flagOpt "--title" p |> Option.defaultValue ""
    let projectId = projectIdOrDefault p
    let resolvedByResult =
        match flagOpt "--resolved-by-workflow" p with
        | None -> Ok None
        | Some s ->
            match parseId s with
            | Some id -> Ok (Some id)
            | None -> Error "--resolved-by-workflow requires a positive workflow id"
    if String.IsNullOrWhiteSpace title then
        eprintfn "Usage: samay failures record --title <t> --description <d> --error <e> --attempt <a> [--project-id <id>] [--resolved-by-workflow <id>]"
        return 2
    else
        match resolvedByResult with
        | Error message ->
            eprintfn "Error: %s" message
            return 2
        | Ok resolvedBy ->
            let! precheck =
                match resolvedBy with
                | None -> Task.FromResult (Ok ())
                | Some workflowId -> task {
                    let! workflow = learning.GetWorkflowAsync(workflowId, CancellationToken.None)
                    match workflow with
                    | None -> return Error (sprintf "Workflow #%d not found" workflowId)
                    | Some w when w.ProjectId <> projectId ->
                        return Error (sprintf "Workflow #%d belongs to project '%s', not '%s'" workflowId w.ProjectId projectId)
                    | Some _ -> return Ok ()
                }
            match precheck with
            | Error message ->
                eprintfn "Error: %s" message
                return 1
            | Ok () ->
                let f = {
                    Id = 0L
                    ProjectId = projectId
                    Title = title
                    Description = flagOpt "--description" p |> Option.defaultValue ""
                    Error = flagOpt "--error" p |> Option.defaultValue ""
                    Attempt = flagOpt "--attempt" p |> Option.defaultValue ""
                    CreatedAt = DateTimeOffset.UtcNow
                    ResolvedByWorkflowId = resolvedBy
                }
                let! saved = learning.RecordFailureAsync(f, CancellationToken.None)
                if hasFlag "--json" p then printResultJson (box saved)
                else
                    match resolvedBy with
                    | Some workflowId -> printfn "Recorded failure #%d: %s and linked workflow #%d" saved.Id saved.Title workflowId
                    | None -> printfn "Recorded failure #%d: %s" saved.Id saved.Title
                return 0
}

let private runFailures (p: ParsedArgs) : Task<int> = task {
    let sub = p.Positionals |> List.tryHead |> Option.defaultValue ""
    let rest = if p.Positionals.IsEmpty then [] else p.Positionals.Tail
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let learning = store :> ILearningStore
        match sub with
        | "search" ->
            let query = String.concat " " rest
            if String.IsNullOrWhiteSpace query then
                eprintfn "Usage: samay failures search <query> [--project-id <id>] [--limit <n>]"
                return 2
            else
                let! items =
                    learning.SearchFailuresAsync(
                        query,
                        flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)),
                        flagInt "--limit" p |> Option.defaultValue 5,
                        CancellationToken.None)
                if hasFlag "--json" p then printResultJson (box items)
                else
                    let! withSolutions = Formatting.resolveFailureWorkflowsAsync learning items CancellationToken.None
                    if withSolutions.IsEmpty then printfn "No matching failures."
                    else printfn "%s" (Formatting.formatFailuresWithSolutions withSolutions)
                return 0
        | "list" | "" ->
            let! items =
                learning.ListFailuresAsync(
                    flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)),
                    flagInt "--limit" p |> Option.defaultValue 10,
                    CancellationToken.None)
            if hasFlag "--json" p then printResultJson (box items)
            else
                let! withSolutions = Formatting.resolveFailureWorkflowsAsync learning items CancellationToken.None
                printfn "%s" (Formatting.formatFailuresWithSolutions withSolutions)
            return 0
        | "get" ->
            match rest |> List.tryHead |> Option.bind parseId with
            | None ->
                eprintfn "Usage: samay failures get <id> [--json]"
                return 2
            | Some id ->
                let! item = learning.GetFailureAsync(id, CancellationToken.None)
                match item with
                | Some failure ->
                    if hasFlag "--json" p then printResultJson (box failure)
                    else
                        let! workflow =
                            match failure.ResolvedByWorkflowId with
                            | Some workflowId -> learning.GetWorkflowAsync(workflowId, CancellationToken.None)
                            | None -> Task.FromResult None
                        printfn "%s" (Formatting.formatFailureWithSolution failure workflow)
                    return 0
                | None ->
                    eprintfn "Failure not found: %d" id
                    return 1
        | "delete" ->
            match rest |> List.tryHead |> Option.bind parseId with
            | None ->
                eprintfn "Usage: samay failures delete <id>"
                return 2
            | Some id ->
                let! deleted = learning.DeleteFailureAsync(id, CancellationToken.None)
                if deleted then printfn "Deleted failure #%d" id else printfn "Failure not found: %d" id
                return (if deleted then 0 else 1)
        | "link" ->
            let failureId = rest |> List.tryHead |> Option.bind parseId
            let workflowId =
                match flagOpt "--workflow" p |> Option.bind parseId with
                | Some id -> Some id
                | None -> rest |> List.tryItem 1 |> Option.bind parseId
            match failureId, workflowId with
            | Some fid, Some wid ->
                let! linked = learning.LinkFailureToWorkflowAsync(fid, wid, CancellationToken.None)
                if linked then
                    printfn "Linked failure #%d to workflow #%d" fid wid
                    return 0
                else
                    eprintfn "Failure #%d or workflow #%d was not found in the same project" fid wid
                    return 1
            | _ ->
                eprintfn "Usage: samay failures link <failure-id> --workflow <workflow-id>"
                return 2
        | "record" ->
            return! recordFailure p learning
        | _ ->
            eprintfn "Usage: samay failures <search|list|record|get|delete|link> ..."
            return 2
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

let private runIndex (p: ParsedArgs) : Task<int> = task {
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let root =
            flagOpt "--project" p
            |> Option.map Path.GetFullPath
            |> Option.defaultValue (Directory.GetCurrentDirectory())
        if not (Directory.Exists root) then
            eprintfn "Project directory not found: %s" root
            return 2
        else
            let projectId =
                match flagOpt "--project-id" p with
                | Some id when not (String.IsNullOrWhiteSpace id) -> id.Trim()
                | _ ->
                    let name = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    if String.IsNullOrWhiteSpace name then "default" else name
            let maxFiles = flagInt "--max-files" p |> Option.defaultValue 500
            let! result = ProjectIndexer.indexProjectAsync (store :> IMemoryStore) projectId root maxFiles CancellationToken.None
            if hasFlag "--json" p then printResultJson (box result)
            else
                printfn "Indexed %d files (%d chunks, %d symbols, %d skipped) into project '%s'" result.FilesIndexed result.ChunksIndexed result.SymbolsIndexed result.SkippedFiles result.ProjectId
                if result.EntriesRemoved > 0 then
                    printfn "Removed %d outdated index entries" result.EntriesRemoved
            if result.FilesOverLimit > 0 then
                eprintfn "Warning: %d files were left out by the limit of %d. Use --max-files to raise it." result.FilesOverLimit maxFiles
            return 0
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

// ---------------------------------------------------------------- stats

let private runStats (p: ParsedArgs) : Task<int> = task {
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let statsStore = store :> IStatsStore
        let projectId = flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
        let sinceResult =
            match flagOpt "--since" p with
            | Some text -> StatsWindow.parseSince DateTimeOffset.UtcNow text |> Result.map Some
            | None -> Ok None
        match sinceResult with
        | Error message ->
            eprintfn "Error: %s" message
            return 2
        | Ok since ->
            let! stats = statsStore.GetProjectStatsAsync(projectId, since, CancellationToken.None)
            if hasFlag "--json" p then
                printResultJson (box stats)
            else
                match stats.ProjectId, stats.Since with
                | Some id, Some date -> printfn "Samay stats for project '%s' since %s" id (date.ToString("yyyy-MM-dd"))
                | Some id, None -> printfn "Samay stats for project '%s'" id
                | None, Some date -> printfn "Samay stats for all projects since %s" (date.ToString("yyyy-MM-dd"))
                | None, None -> printfn "Samay stats for all projects"
                printfn "  memories        : %d (%d notes, %d index entries)" stats.Memories stats.Notes stats.IndexEntries
                printfn "  failures        : %d" stats.Failures
                printfn "  repeated        : %d (%.0f%%)" stats.RepeatedFailures (stats.RepeatRate * 100.0)
                printfn "  linked failures : %d" stats.LinkedFailures
                printfn "  workflows       : %d (%d verified)" stats.Workflows stats.VerifiedWorkflows
            return 0
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

// ---------------------------------------------------------------- backup

let private runBackup (p: ParsedArgs) : Task<int> = task {
    match p.Positionals |> List.tryHead |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)) with
    | None ->
        eprintfn "Usage: samay backup <path> [--config <file>] [--db <path>]"
        return 2
    | Some destination ->
        try
            let config = loadConfig p
            let store, _embedder = SamayAgent.createStore config
            let backupStore = store :> IBackupStore
            let fullPath = Path.GetFullPath destination
            do! backupStore.BackupToAsync(fullPath, CancellationToken.None)
            printfn "Backed up database to %s" fullPath
            return 0
        with ex ->
            eprintfn "Error: %s" ex.Message
            return 1
}

// ---------------------------------------------------------------- doctor / init

let private printHealth (p: ParsedArgs) (config: SamayConfig) (embedder: IEmbeddingClient) (stats: ProjectStats) : unit =
    let settingsPath =
        flagOpt "--settings" p
        |> Option.defaultValue (ClaudeCodeHooks.defaultSettingsPath ())
        |> Path.GetFullPath
    let hookInstalled = ClaudeCodeHooks.isClaudeHookInstalled settingsPath (hookCommand p)
    let claudeRecall = ClaudeCodeHooks.isClaudeRecallInstalled settingsPath (hookCommand p)
    let openCodeRecall = OpenCodePlugin.isInstalled (pluginsDir p)
    let embeddingDesc =
        match config.Embeddings with
        | Some e when not (String.IsNullOrWhiteSpace e.Kind) && e.Kind.Trim().Equals("local", StringComparison.OrdinalIgnoreCase) ->
            sprintf "built-in local neural embedder (%d dims, offline)" embedder.Dimensions
        | Some e when not (String.IsNullOrWhiteSpace e.Kind) && e.Kind.Trim().Equals("hash", StringComparison.OrdinalIgnoreCase) ->
            sprintf "built-in hash embedder (%d dims, offline)" embedder.Dimensions
        | Some e -> sprintf "http %s (%s)" e.BaseUrl e.Model
        | None -> sprintf "built-in local neural embedder (%d dims, offline)" embedder.Dimensions
    let toolNames =
        Samay.Tools.DefaultTools.forPolicy config.Tools.AllowWrite config.Tools.AllowShell
        |> List.map (fun tool -> tool.Schema.Name)
    if hasFlag "--json" p then
        let report = JsonObject()
        report.["dataDir"] <- JsonValue.Create(config.DataDir)
        report.["dbPath"] <- JsonValue.Create(config.DbPath)
        report.["databaseOk"] <- JsonValue.Create(true)
        report.["offline"] <- JsonValue.Create(config.Offline)
        let provider = JsonObject()
        provider.["kind"] <- JsonValue.Create(config.Provider.Kind)
        provider.["baseUrl"] <- JsonValue.Create(config.Provider.BaseUrl)
        provider.["model"] <- JsonValue.Create(config.Provider.Model)
        report.["provider"] <- provider
        report.["embeddings"] <- JsonValue.Create(embeddingDesc)
        report.["hookInstalled"] <- JsonValue.Create(hookInstalled)
        report.["hookSettingsPath"] <- JsonValue.Create(settingsPath)
        report.["hookCommand"] <- JsonValue.Create(hookCommand p)
        let recall = JsonObject()
        recall.["enabled"] <- JsonValue.Create(config.Recall.Enabled)
        recall.["claudeCode"] <- JsonValue.Create(claudeRecall)
        recall.["openCode"] <- JsonValue.Create(openCodeRecall)
        report.["recall"] <- recall
        report.["stats"] <- JsonSerializer.SerializeToNode(stats, Config.jsonOptions)
        let tools = JsonArray()
        for name in toolNames do tools.Add(JsonValue.Create(name))
        report.["tools"] <- tools
        printResultJson (box report)
    else
        printfn "Samay doctor"
        printfn "  data dir   : %s" config.DataDir
        printfn "  database   : %s (ok, reachable)" config.DbPath
        printfn "  memories   : %d (%d notes, %d index entries)" stats.Memories stats.Notes stats.IndexEntries
        printfn "  failures   : %d (%d repeated, %d linked)" stats.Failures stats.RepeatedFailures stats.LinkedFailures
        printfn "  workflows  : %d (%d verified)" stats.Workflows stats.VerifiedWorkflows
        printfn "  offline    : %b" config.Offline
        printfn "  provider   : %s %s model=%s" config.Provider.Kind config.Provider.BaseUrl config.Provider.Model
        printfn "  embeddings : %s" embeddingDesc
        printfn "  claude hook: %s (%s)" (if hookInstalled then "installed" else "not installed") settingsPath
        printfn "  recall     : %s (Claude Code: %s, OpenCode: %s)"
            (if config.Recall.Enabled then "on" else "off")
            (if claudeRecall then "installed" else "not installed")
            (if openCodeRecall then "installed" else "not installed")
        printfn "  tools      : %s" (String.concat ", " toolNames)

let private runDoctor (p: ParsedArgs) : Task<int> = task {
    try
        let config = loadConfig p
        let store, embedder = SamayAgent.createStore config
        let statsStore = store :> IStatsStore
        let! stats = statsStore.GetProjectStatsAsync(None, None, CancellationToken.None)
        printHealth p config embedder stats
        return 0
    with ex ->
        eprintfn "Doctor failed: %s" ex.Message
        return 1
}

let private runInit (p: ParsedArgs) : Task<int> = task {
    let path =
        match flagOpt "--config" p with
        | Some c -> c
        | None -> Path.Combine(Config.defaultDataDir (), "config.json")
    if Config.trySaveNew path (Config.defaults ()) then printfn "Wrote default config to %s" path
    else printfn "A config file already exists at %s. It was left unchanged." path
    return 0
}

/// Print every character as it is stored: as UTF-8 to a file or another program, and as Unicode in a Windows console.
let private useUnicodeOutput () =
    // With this encoding .NET writes UTF-16 to the console and leaves the console's own code page alone.
    if OperatingSystem.IsWindows() && not (Console.IsOutputRedirected && Console.IsErrorRedirected) then
        try Console.OutputEncoding <- Text.Encoding.Unicode
        with :? IOException -> ()
    let utf8 (stream: Stream) = new StreamWriter(stream, Text.UTF8Encoding false, AutoFlush = true)
    if Console.IsOutputRedirected then Console.SetOut(utf8 (Console.OpenStandardOutput()))
    if Console.IsErrorRedirected then Console.SetError(utf8 (Console.OpenStandardError()))

[<EntryPoint>]
let main argv =
    try
        useUnicodeOutput ()
        let p = parseArgs argv
        let command = p.Positionals |> List.tryHead |> Option.defaultValue ""
        let rest = if p.Positionals.IsEmpty then [] else p.Positionals.Tail
        let p = { p with Positionals = rest }
        if hasFlag "--version" p || command = "version" then
            printfn "samay 0.1.0"
            0
        elif hasFlag "--help" p || hasFlag "-h" p || command = "help" || String.IsNullOrWhiteSpace command then
            printUsage ()
            0
        else
            let work =
                match command with
                | "mcp" -> runMcp p
                | "ask" -> runAsk p
                | "memory" -> runMemory p
                | "index" -> runIndex p
                | "workflows" -> runWorkflows p
                | "failures" -> runFailures p
                | "stats" -> runStats p
                | "backup" -> runBackup p
                | "hook" | "hooks" -> runHook p
                | "recall" -> runRecall p
                | "doctor" -> runDoctor p
                | "init" -> runInit p
                | other ->
                    eprintfn "Unknown command: %s (run 'samay --help')" other
                    Task.FromResult 2
            work.GetAwaiter().GetResult()
    with ex ->
        eprintfn "Error: %s" ex.Message
        1

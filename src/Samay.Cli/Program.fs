module Samay.Cli.Program

open System
open System.IO
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.Extensions.Hosting
open Samay.Core
open Samay.Memory
open Samay.Agent
open Samay.Mcp

let private printUsage () =
    printfn """Samay — modular local-first AI development platform

Usage:
  samay <command> [options]

Commands:
  mcp        Run the MCP memory server over stdio (product A: Brain for Claude Code/OpenCode/Cline)
  ask        Run the agent on a prompt (product B toolkit via CLI)
  memory     Manage project memory: add | search | recent | get | delete
  index      Index a project into the Brain: index [--project <dir>] [--project-id <id>]
  workflows  Search recorded workflows: workflows search <query>
  failures   List recorded failures: failures list
  serve      Start the local HTTP API with auth + audit (product D)
  doctor     Validate configuration and storage
  init       Write a default config file
  version    Print version

Common options:
  --config <path>      Config JSON file (default ~/.samay/config.json or $SAMAY_CONFIG)
  --data-dir <path>    Override data directory ($SAMAY_DATA_DIR)
  --db <path>          Override SQLite database path ($SAMAY_DB_PATH)
  --project-id <id>    Project identifier (default 'default' or directory name)
  --json               Print JSON output where supported

Ask options:
  --project <dir>      Working directory for the agent (default: current directory)
  --max-steps <n>      Maximum tool-call steps
  --mock               Use the deterministic mock provider (offline smoke test)

Serve options:
  --bind <addr>        Bind address (default from config: 127.0.0.1)
  --port <n>           Port (default from config: 5000)
  --urls <url>         Explicit listen URL (e.g. http://127.0.0.1:5000)
  --api-key <key>      Add an API key (repeatable)
  --require-auth       Force API key authentication
  --allow-write        Allow agent file writes
  --allow-shell        Allow agent shell commands

Environment:
  SAMAY_DATA_DIR, SAMAY_DB_PATH, SAMAY_CONFIG, SAMAY_OFFLINE,
  SAMAY_PROVIDER_KIND, SAMAY_BASE_URL, SAMAY_MODEL, SAMAY_API_KEY,
  SAMAY_EMBEDDINGS_URL, SAMAY_EMBEDDINGS_MODEL, SAMAY_EMBEDDINGS_API_KEY,
  SAMAY_BIND, SAMAY_PORT, SAMAY_REQUIRE_AUTH, SAMAY_API_KEYS, SAMAY_ALLOWED_ROOTS,
  SAMAY_ALLOW_WRITE, SAMAY_ALLOW_SHELL, SAMAY_MAX_STEPS
"""

type private ParsedArgs = {
    Flags: Map<string, string list>
    Positionals: string list
}

let private parseArgs (argv: string[]) : ParsedArgs =
    let valueFlags =
        set [
            "--config"; "--data-dir"; "--db"; "--project"; "--project-id"; "--max-steps"
            "--kind"; "--tags"; "--limit"; "--importance"; "--port"; "--bind"; "--api-key"
            "--urls"; "--title"; "--description"; "--plan"; "--result"; "--error"; "--attempt"
            "--query"; "--content"; "--max-files"
        ]
    let boolFlags =
        set [
            "--mock"; "--json"; "--help"; "-h"; "--version"; "--verified"; "--no-verify"
            "--allow-write"; "--allow-shell"; "--offline"; "--require-auth"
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
let private flagAll name (p: ParsedArgs) = Map.tryFind name p.Flags |> Option.defaultValue []
let private flagInt name (p: ParsedArgs) =
    flagOpt name p
    |> Option.bind (fun s -> match Int32.TryParse s with | true, n -> Some n | _ -> None)
let private flagFloat name (p: ParsedArgs) =
    flagOpt name p
    |> Option.bind (fun s -> match Double.TryParse(s, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture) with | true, v -> Some v | _ -> None)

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

let private runMcp (p: ParsedArgs) : Task<int> = task {
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let memory = store :> IMemoryStore
        let learning = store :> ILearningStore
        let tools = McpTools.create memory learning
        let server = McpServer(tools, serverName = "samay", serverVersion = "0.1.0")
        eprintfn "Samay MCP server ready (db=%s, tools=%d)" config.DbPath tools.Length
        do! server.RunStdioAsync()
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
                AllowWrite = config.Server.AllowWrite || hasFlag "--allow-write" p
                AllowShell = config.Server.AllowShell || hasFlag "--allow-shell" p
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
        | "search" ->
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
        | "recent" ->
            let projectId = flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
            let limit = flagInt "--limit" p |> Option.defaultValue 10
            let! records = memory.RecentAsync(projectId, limit, CancellationToken.None)
            if hasFlag "--json" p then printResultJson (box records)
            elif records.IsEmpty then printfn "No memories stored yet."
            else printfn "%s" (records |> List.map Formatting.formatMemoryRecord |> String.concat "\n\n")
            return 0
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
                printfn "%s" (if deleted then sprintf "Deleted memory %s" id else sprintf "Memory not found: %s" id)
                return (if deleted then 0 else 1)
        | _ ->
            eprintfn "Usage: samay memory <add|search|recent|get|delete> ..."
            return 2
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

// ---------------------------------------------------------------- workflows / failures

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
        | "record" ->
            let title = flagOpt "--title" p |> Option.defaultValue ""
            let plan = flagOpt "--plan" p |> Option.defaultValue ""
            if String.IsNullOrWhiteSpace title || String.IsNullOrWhiteSpace plan then
                eprintfn "Usage: samay workflows record --title <t> --description <d> --plan <p> --result <r> [--tags a,b] [--project-id <id>] [--no-verify]"
                return 2
            else
                let wf = {
                    Id = 0L
                    ProjectId = projectIdOrDefault p
                    Title = title
                    Description = flagOpt "--description" p |> Option.defaultValue ""
                    Plan = plan
                    Result = flagOpt "--result" p |> Option.defaultValue ""
                    Tags = flagOpt "--tags" p |> Option.map splitTags |> Option.defaultValue []
                    Verified = not (hasFlag "--no-verify" p)
                    CreatedAt = DateTimeOffset.UtcNow
                }
                let! saved = learning.RecordWorkflowAsync(wf, CancellationToken.None)
                if hasFlag "--json" p then printResultJson (box saved)
                else printfn "Recorded workflow #%d: %s" saved.Id saved.Title
                return 0
        | _ ->
            eprintfn "Usage: samay workflows <search|record> ..."
            return 2
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

let private runFailures (p: ParsedArgs) : Task<int> = task {
    let sub = p.Positionals |> List.tryHead |> Option.defaultValue ""
    try
        let config = loadConfig p
        let store, _embedder = SamayAgent.createStore config
        let learning = store :> ILearningStore
        match sub with
        | "list" | "" ->
            let! items =
                learning.ListFailuresAsync(
                    flagOpt "--project-id" p |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)),
                    flagInt "--limit" p |> Option.defaultValue 10,
                    CancellationToken.None)
            if hasFlag "--json" p then printResultJson (box items)
            else printfn "%s" (Formatting.formatFailures items)
            return 0
        | "record" ->
            let title = flagOpt "--title" p |> Option.defaultValue ""
            if String.IsNullOrWhiteSpace title then
                eprintfn "Usage: samay failures record --title <t> --description <d> --error <e> --attempt <a> [--project-id <id>]"
                return 2
            else
                let f = {
                    Id = 0L
                    ProjectId = projectIdOrDefault p
                    Title = title
                    Description = flagOpt "--description" p |> Option.defaultValue ""
                    Error = flagOpt "--error" p |> Option.defaultValue ""
                    Attempt = flagOpt "--attempt" p |> Option.defaultValue ""
                    CreatedAt = DateTimeOffset.UtcNow
                }
                let! saved = learning.RecordFailureAsync(f, CancellationToken.None)
                if hasFlag "--json" p then printResultJson (box saved)
                else printfn "Recorded failure #%d: %s" saved.Id saved.Title
                return 0
        | _ ->
            eprintfn "Usage: samay failures <list|record> ..."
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
            return 0
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

// ---------------------------------------------------------------- serve / doctor / init

let private runServe (p: ParsedArgs) : Task<int> = task {
    try
        let config = loadConfig p
        let serverCfg =
            { config.Server with
                BindAddress = flagOpt "--bind" p |> Option.defaultValue config.Server.BindAddress
                Port = flagInt "--port" p |> Option.defaultValue config.Server.Port
                RequireAuth = config.Server.RequireAuth || hasFlag "--require-auth" p
                ApiKeys = config.Server.ApiKeys @ flagAll "--api-key" p
                AllowWrite = config.Server.AllowWrite || hasFlag "--allow-write" p
                AllowShell = config.Server.AllowShell || hasFlag "--allow-shell" p }
        let config = { config with Server = serverCfg }
        let agent = SamayAgent.create config
        let app = Samay.Api.Server.createApp config agent (flagOpt "--urls" p)
        do! app.StartAsync()
        let addresses = app.Urls |> Seq.toList
        eprintfn "Samay API listening on %s" (String.concat ", " addresses)
        eprintfn "Auth required: %b | Offline: %b | Provider: %s (%s)" (Samay.Api.Auth.isAuthRequired config) config.Offline config.Provider.Kind config.Provider.Model
        eprintfn "Tools: %s" (agent.Tools.Names |> String.concat ", ")
        do! app.WaitForShutdownAsync()
        return 0
    with ex ->
        eprintfn "Error: %s" ex.Message
        return 1
}

let private runDoctor (p: ParsedArgs) : Task<int> = task {
    try
        let config = loadConfig p
        let store, embedder = SamayAgent.createStore config
        let memory = store :> IMemoryStore
        let! recent = memory.RecentAsync(None, 1, CancellationToken.None)
        let embeddingDesc =
            match config.Embeddings with
            | Some e -> sprintf "http %s (%s)" e.BaseUrl e.Model
            | None -> sprintf "built-in hash embedder (%d dims, offline)" embedder.Dimensions
        printfn "Samay doctor"
        printfn "  data dir   : %s" config.DataDir
        printfn "  database   : %s (ok, reachable)" config.DbPath
        printfn "  memories   : %s" (if recent.IsEmpty then "0" else "at least 1")
        printfn "  offline    : %b" config.Offline
        printfn "  provider   : %s %s model=%s" config.Provider.Kind config.Provider.BaseUrl config.Provider.Model
        printfn "  embeddings : %s" embeddingDesc
        printfn "  server     : http://%s:%d (authRequired=%b)" config.Server.BindAddress config.Server.Port (Samay.Api.Auth.isAuthRequired config)
        printfn "  tools      : %s" (Samay.Tools.DefaultTools.forPolicy config.Server.AllowWrite config.Server.AllowShell |> List.map (fun t -> t.Schema.Name) |> String.concat ", ")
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
    Config.save path (Config.defaults ())
    printfn "Wrote default config to %s" path
    return 0
}

[<EntryPoint>]
let main argv =
    try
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
                | "serve" -> runServe p
                | "doctor" -> runDoctor p
                | "init" -> runInit p
                | other ->
                    eprintfn "Unknown command: %s (run 'samay --help')" other
                    Task.FromResult 2
            work.GetAwaiter().GetResult()
    with ex ->
        eprintfn "Error: %s" ex.Message
        1

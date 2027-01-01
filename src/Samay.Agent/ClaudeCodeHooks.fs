namespace Samay.Agent

open System
open System.IO
open System.Text.RegularExpressions
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Samay.Core

/// Parses Claude Code hook events and records failed shell commands as failures.
module ClaudeCodeHooks =

    let private tryProp (o: JsonObject) (names: string list) : JsonNode option =
        names
        |> List.tryPick (fun name ->
            let mutable node : JsonNode = null
            if o.TryGetPropertyValue(name, &node) && not (isNull node) then Some node else None)

    let private textOf (node: JsonNode) : string =
        match node with
        | :? JsonValue as v ->
            let mutable s = ""
            if v.TryGetValue<string>(&s) then s else node.ToJsonString()
        | other -> other.ToJsonString()

    let private asString (node: JsonNode option) : string option =
        node |> Option.map textOf

    let private asBool (node: JsonNode option) : bool option =
        match node with
        | None -> None
        | Some (:? JsonValue as v) ->
            let mutable b = false
            if v.TryGetValue<bool>(&b) then Some b
            else
                match asString (Some v) with
                | Some s ->
                    match Boolean.TryParse(s.Trim()) with
                    | true, parsed -> Some parsed
                    | _ -> None
                | None -> None
        | Some _ -> None

    let private asInt64 (node: JsonNode option) : int64 option =
        match node with
        | None -> None
        | Some (:? JsonValue as v) ->
            let mutable i = 0L
            if v.TryGetValue<int64>(&i) then Some i
            else
                let mutable d = 0.0
                if v.TryGetValue<double>(&d) then Some (int64 d)
                else
                    match asString (Some v) with
                    | Some s ->
                        match Int64.TryParse(s.Trim()) with
                        | true, parsed -> Some parsed
                        | _ -> None
                    | None -> None
        | Some _ -> None

    let private asObject (node: JsonNode option) : JsonObject option =
        match node with
        | Some (:? JsonObject as o) -> Some o
        | Some (:? JsonValue as v) ->
            match asString (Some v) with
            | Some s when s.TrimStart().StartsWith("{", StringComparison.Ordinal) ->
                try
                    match JsonNode.Parse(s) with
                    | :? JsonObject as o -> Some o
                    | _ -> None
                with _ -> None
            | _ -> None
        | _ -> None

    type private ParsedHook = {
        EventName: string
        ToolName: string
        Command: string
        Cwd: string option
        ErrorText: string
        Failed: bool
        Interrupted: bool
    }

    let private normalizeName (s: string) =
        if isNull s then ""
        else s.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "")

    let private nonBlank (s: string) = not (String.IsNullOrWhiteSpace s)

    let private clip (maxLength: int) (s: string) =
        if isNull s then ""
        elif s.Length <= maxLength then s
        else s.Substring(0, maxLength) + "\n...[truncated]"

    let private parseExitCode (s: string) : int64 option =
        let m = Regex.Match(s, @"(?im)(?:^|\b)exit[_ ]?code\s*[:=]?\s*(-?\d+)")
        if m.Success then
            match Int64.TryParse m.Groups.[1].Value with
            | true, n -> Some n
            | _ -> None
        else None

    let private parseHookInput (json: string) : Result<ParsedHook, string> =
        try
            let node = JsonNode.Parse(json)
            match node with
            | :? JsonObject as o ->
                let eventName = tryProp o [ "hook_event_name"; "hookEventName"; "event" ] |> asString |> Option.defaultValue ""
                let toolName = tryProp o [ "tool_name"; "toolName" ] |> asString |> Option.defaultValue ""
                let toolInput = tryProp o [ "tool_input"; "toolInput" ] |> asObject
                let command =
                    match toolInput with
                    | Some ti -> tryProp ti [ "command"; "cmd"; "script" ] |> asString |> Option.defaultValue ""
                    | None -> tryProp o [ "command"; "cmd" ] |> asString |> Option.defaultValue ""
                let cwd =
                    tryProp o [ "cwd"; "working_directory"; "workingDirectory" ]
                    |> asString
                    |> Option.filter nonBlank
                let responseNode = tryProp o [ "tool_response"; "toolResponse" ]
                let responseObj = responseNode |> asObject
                let responseString =
                    match responseObj, responseNode |> asString with
                    | Some _, _ -> None
                    | None, Some s when s.TrimStart().StartsWith("{", StringComparison.Ordinal) ->
                        match asObject (Some (JsonValue.Create s)) with
                        | Some _ -> None
                        | None -> Some s
                    | None, other -> other
                let responseObj =
                    match responseObj with
                    | Some _ -> responseObj
                    | None ->
                        match responseString with
                        | Some s when s.TrimStart().StartsWith("{", StringComparison.Ordinal) ->
                            try
                                match JsonNode.Parse(s) with
                                | :? JsonObject as o -> Some o
                                | _ -> None
                            with _ -> None
                        | _ -> None
                let responseString = if responseObj.IsSome then None else responseString
                let fromResponse names = responseObj |> Option.bind (fun ro -> tryProp ro names)
                let topError = tryProp o [ "error"; "message" ] |> asString
                let responseError = fromResponse [ "error"; "message" ] |> asString
                let stderr = fromResponse [ "stderr" ] |> asString
                let stdout = fromResponse [ "stdout"; "output"; "content"; "text" ] |> asString
                let exitCode =
                    match tryProp o [ "exit_code"; "exitCode" ] |> asInt64 with
                    | Some n -> Some n
                    | None -> fromResponse [ "exit_code"; "exitCode" ] |> asInt64
                let isErrorFlag =
                    match tryProp o [ "is_error"; "isError" ] |> asBool with
                    | Some b -> Some b
                    | None -> fromResponse [ "is_error"; "isError" ] |> asBool
                let successFlag = fromResponse [ "success" ] |> asBool
                let status = fromResponse [ "status" ] |> asString |> Option.map normalizeName
                let interrupted =
                    (tryProp o [ "interrupted"; "is_interrupt"; "isInterrupt" ] |> asBool |> Option.defaultValue false)
                    || (fromResponse [ "interrupted" ] |> asBool |> Option.defaultValue false)
                let eventFailure = normalizeName eventName = "posttoolusefailure"
                let errorPresent =
                    [ topError; responseError ] |> List.exists (fun s -> s |> Option.exists nonBlank)
                let exitFailed = exitCode |> Option.exists (fun n -> n <> 0L)
                let flagFailed =
                    isErrorFlag = Some true
                    || successFlag = Some false
                    || match status with
                       | Some s -> s = "error" || s = "failed" || s = "failure"
                       | None -> false
                let stringFailed =
                    responseString |> Option.bind parseExitCode |> Option.exists (fun n -> n <> 0L)
                let failed = eventFailure || errorPresent || exitFailed || flagFailed || stringFailed
                let parts = ResizeArray<string>()
                let addPart (value: string option) =
                    match value with
                    | Some s when nonBlank s ->
                        let trimmed = s.Trim()
                        if not (parts |> Seq.exists (fun p -> p.Contains(trimmed, StringComparison.Ordinal) || trimmed.Contains(p, StringComparison.Ordinal))) then
                            parts.Add trimmed
                    | _ -> ()
                addPart topError
                addPart responseError
                match exitCode with
                | Some n when n <> 0L -> parts.Add(sprintf "Exit code %d" n)
                | _ -> ()
                addPart stderr
                if parts.Count = 0 then addPart stdout
                if parts.Count = 0 then addPart responseString
                let errorText =
                    if parts.Count > 0 then String.concat "\n" parts
                    elif failed then "Command failed"
                    else ""
                Ok {
                    EventName = eventName
                    ToolName = toolName
                    Command = if isNull command then "" else command
                    Cwd = cwd
                    ErrorText = clip 8000 (SecretRedaction.redact errorText)
                    Failed = failed
                    Interrupted = interrupted
                }
            | _ -> Error "Hook input is not a JSON object"
        with ex ->
            Error (sprintf "Invalid hook JSON: %s" ex.Message)

    let private shellTools =
        set [ "bash"; "shell"; "sh"; "zsh"; "powershell"; "pwsh"; "cmd"; "terminal"; "exec"; "run_command"; "runcommand" ]

    let private isShellTool (name: string) =
        let normalized = name.Trim().ToLowerInvariant()
        normalized = "" || shellTools.Contains normalized

    /// The project id for a folder: its name, or "default" when it has none.
    let projectIdFromFolder (folder: string option) : string =
        match folder with
        | None -> "default"
        | Some path ->
            let trimmed = path.Trim().TrimEnd('/', '\\')
            if trimmed = "" || trimmed.EndsWith(":", StringComparison.Ordinal) then "default"
            else
                let parts = trimmed.Split([| '/'; '\\' |], StringSplitOptions.RemoveEmptyEntries)
                if parts.Length = 0 then "default" else parts.[parts.Length - 1]

    let private firstLine (s: string) =
        if isNull s then ""
        else
            s.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.tryHead
            |> Option.defaultValue s
            |> fun line -> line.Trim()

    let private buildFailure (projectIdOverride: string option) (projectDir: string option) (parsed: ParsedHook) : FailureRecord =
        let projectId =
            projectIdOverride
            |> Option.filter nonBlank
            |> Option.map (fun s -> s.Trim())
            |> Option.defaultWith (fun () -> projectIdFromFolder (projectDir |> Option.filter nonBlank |> Option.orElse parsed.Cwd))
        // Redact before shortening: a secret cut in half no longer looks like one.
        let command = SecretRedaction.redact parsed.Command
        let titleLine = firstLine command
        let title =
            let snippet = if titleLine.Length > 80 then titleLine.Substring(0, 80) + "..." else titleLine
            CapturedFailure.titlePrefix + snippet
        let description =
            match parsed.Cwd with
            | Some cwd -> sprintf "%s in %s (Claude Code %s)" CapturedFailure.descriptionPrefix cwd parsed.ToolName
            | None -> sprintf "%s (Claude Code %s)" CapturedFailure.descriptionPrefix parsed.ToolName
        {
            Id = 0L
            ProjectId = projectId
            Title = title
            Description = description
            Error = parsed.ErrorText
            Attempt = clip 4000 command
            CreatedAt = DateTimeOffset.UtcNow
            ResolvedByWorkflowId = None
        }

    /// Parse one Claude Code hook payload and record it when it is a failed shell command.
    /// `projectDir` is the folder the session started in. It names the project, because a command can run in a subfolder.
    /// Returns Ok None for successful commands, other tools and interrupted commands.
    let captureAsync (learning: ILearningStore) (projectIdOverride: string option) (projectDir: string option) (json: string) (ct: CancellationToken) : Task<Result<FailureRecord option, string>> = task {
        match parseHookInput json with
        | Error message -> return Error message
        | Ok parsed ->
            if parsed.Interrupted then return Ok None
            elif not parsed.Failed then return Ok None
            elif not (isShellTool parsed.ToolName) then return Ok None
            elif String.IsNullOrWhiteSpace parsed.Command then return Ok None
            else
                try
                    let! saved = learning.RecordFailureAsync(buildFailure projectIdOverride projectDir parsed, ct)
                    return Ok (Some saved)
                with ex ->
                    return Error ex.Message
    }

    /// The prompt and folder of a UserPromptSubmit event, or None for every other event.
    let tryReadPrompt (json: string) : (string * string option) option =
        try
            match JsonNode.Parse json with
            | :? JsonObject as o ->
                let eventName = tryProp o [ "hook_event_name"; "hookEventName" ] |> asString |> Option.defaultValue ""
                if normalizeName eventName <> "userpromptsubmit" then None
                else
                    Some (tryProp o [ "prompt" ] |> asString |> Option.defaultValue "",
                          tryProp o [ "cwd" ] |> asString |> Option.filter nonBlank)
            | _ -> None
        with _ -> None

    /// Default Claude Code user settings file.
    let defaultSettingsPath () : string =
        match Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") with
        | null | "" ->
            let home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            Path.Combine(home, ".claude", "settings.json")
        | dir -> Path.Combine(dir, "settings.json")

    let private commandMatches (node: JsonNode) (command: string) =
        match node with
        | :? JsonObject as o ->
            let mutable value : JsonNode = null
            if o.TryGetPropertyValue("command", &value) then
                match value with
                | :? JsonValue as v ->
                    let mutable s = ""
                    v.TryGetValue<string>(&s) && s.Trim() = command
                | _ -> false
            else false
        | _ -> false

    let private hasHookCommand (entries: JsonArray) (command: string) =
        entries
        |> Seq.exists (fun entry ->
            match entry with
            | :? JsonObject as eo ->
                let mutable hooksNode : JsonNode = null
                if eo.TryGetPropertyValue("hooks", &hooksNode) then
                    match hooksNode with
                    | :? JsonArray as hooks -> hooks |> Seq.exists (fun h -> commandMatches h command)
                    | _ -> false
                else false
            | _ -> false)

    let private ensureEventHook (hooks: JsonObject) (eventName: string) (matcherName: string option) (timeoutSeconds: int option) (command: string) : bool =
        let mutable existing : JsonNode = null
        let entries =
            if hooks.TryGetPropertyValue(eventName, &existing) && not (isNull existing) then
                match existing with
                | :? JsonArray as arr -> arr
                | _ -> raise (InvalidOperationException(sprintf "Claude Code setting hooks.%s is not an array" eventName))
            else
                let arr = JsonArray()
                hooks.[eventName] <- arr
                arr
        if hasHookCommand entries command then false
        else
            let hook = JsonObject()
            hook.["type"] <- JsonValue.Create("command")
            hook.["command"] <- JsonValue.Create(command)
            timeoutSeconds |> Option.iter (fun seconds -> hook.["timeout"] <- JsonValue.Create(seconds))
            let hookList = JsonArray()
            hookList.Add(hook)
            let matcher = JsonObject()
            matcherName |> Option.iter (fun name -> matcher.["matcher"] <- JsonValue.Create(name))
            matcher.["hooks"] <- hookList
            entries.Add(matcher)
            true

    let private removeCommandFromEntries (entries: JsonArray) (command: string) : JsonArray * bool =
        let kept = JsonArray()
        let mutable changed = false
        for entry in entries do
            match entry with
            | :? JsonObject as entryObj ->
                let mutable hooksNode : JsonNode = null
                if entryObj.TryGetPropertyValue("hooks", &hooksNode) then
                    match hooksNode with
                    | :? JsonArray as hooks ->
                        let keptHooks = JsonArray()
                        let mutable removed = false
                        for hook in hooks do
                            if commandMatches hook command then
                                removed <- true
                            else
                                keptHooks.Add(hook.DeepClone())
                        if removed then
                            changed <- true
                            if keptHooks.Count > 0 then
                                let clone = entryObj.DeepClone() :?> JsonObject
                                clone.["hooks"] <- keptHooks
                                kept.Add(clone)
                        else
                            kept.Add(entryObj.DeepClone())
                    | _ -> kept.Add(entryObj.DeepClone())
                else
                    kept.Add(entryObj.DeepClone())
            | other -> kept.Add(other.DeepClone())
        kept, changed

    /// Remove the Samay hook from a Claude Code settings file, keeping other settings and hooks.
    /// Returns Ok true when the file changed, Ok false when nothing matched.
    let uninstallClaudeHook (settingsPath: string) (command: string) : Result<bool, string> =
        try
            if not (File.Exists settingsPath) then Ok false
            else
                let text = File.ReadAllText settingsPath
                if String.IsNullOrWhiteSpace text then Ok false
                else
                    match JsonNode.Parse(text) with
                    | :? JsonObject as root ->
                        let mutable hooksNode : JsonNode = null
                        if not (root.TryGetPropertyValue("hooks", &hooksNode)) || isNull hooksNode then Ok false
                        else
                            match hooksNode with
                            | :? JsonObject as hooks ->
                                let eventNames = [ for kv in hooks -> kv.Key ]
                                let mutable changed = false
                                for eventName in eventNames do
                                    let mutable eventNode : JsonNode = null
                                    if hooks.TryGetPropertyValue(eventName, &eventNode) && not (isNull eventNode) then
                                        match eventNode with
                                        | :? JsonArray as entries ->
                                            let kept, eventChanged = removeCommandFromEntries entries command
                                            if eventChanged then
                                                changed <- true
                                                if kept.Count = 0 then hooks.Remove(eventName) |> ignore
                                                else hooks.[eventName] <- kept
                                        | _ -> ()
                                if changed then
                                    if hooks.Count = 0 then root.Remove("hooks") |> ignore
                                    let dir = Path.GetDirectoryName(Path.GetFullPath settingsPath)
                                    if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory(dir) |> ignore
                                    let options = JsonSerializerOptions(WriteIndented = true)
                                    File.WriteAllText(settingsPath, root.ToJsonString(options) + Environment.NewLine)
                                Ok changed
                            | _ -> Error "Settings 'hooks' is not a JSON object"
                    | _ -> Error "Settings file is not a JSON object"
        with ex ->
            Error ex.Message

    let private hasEventHooks (eventNames: string list) (settingsPath: string) (command: string) : bool =
        try
            if not (File.Exists settingsPath) then false
            else
                let text = File.ReadAllText settingsPath
                if String.IsNullOrWhiteSpace text then false
                else
                    match JsonNode.Parse(text) with
                    | :? JsonObject as root ->
                        let mutable hooksNode : JsonNode = null
                        if not (root.TryGetPropertyValue("hooks", &hooksNode)) || isNull hooksNode then false
                        else
                            match hooksNode with
                            | :? JsonObject as hooks ->
                                let eventHasHook eventName =
                                    let mutable eventNode : JsonNode = null
                                    if hooks.TryGetPropertyValue(eventName, &eventNode) && not (isNull eventNode) then
                                        match eventNode with
                                        | :? JsonArray as entries -> hasHookCommand entries command
                                        | _ -> false
                                    else false
                                eventNames |> List.forall eventHasHook
                            | _ -> false
                    | _ -> false
        with _ -> false

    /// True when both Claude Code capture hooks are present in the settings file.
    let isClaudeHookInstalled (settingsPath: string) (command: string) : bool =
        hasEventHooks [ "PostToolUse"; "PostToolUseFailure" ] settingsPath command

    /// True when the hook that adds past notes to prompts is present in the settings file.
    let isClaudeRecallInstalled (settingsPath: string) (command: string) : bool =
        hasEventHooks [ "UserPromptSubmit" ] settingsPath command

    /// Add the Samay hook to a Claude Code settings file, keeping existing settings and hooks. Without recall, only
    /// the capture hooks are added, and a recall hook from an earlier install is removed.
    /// Returns Ok true when the file changed, Ok false when everything was already in place.
    let installClaudeHook (settingsPath: string) (command: string) (recall: bool) : Result<bool, string> =
        try
            let root =
                if File.Exists settingsPath then
                    let text = File.ReadAllText settingsPath
                    if String.IsNullOrWhiteSpace text then JsonObject()
                    else
                        match JsonNode.Parse(text) with
                        | :? JsonObject as o -> o
                        | _ -> failwith "Settings file is not a JSON object"
                else JsonObject()
            let hooksNode =
                let mutable existing : JsonNode = null
                if root.TryGetPropertyValue("hooks", &existing) && not (isNull existing) then
                    match existing with
                    | :? JsonObject as o -> o
                    | _ -> failwith "Settings 'hooks' is not a JSON object"
                else
                    let o = JsonObject()
                    root.["hooks"] <- o
                    o
            let addedPostToolUse = ensureEventHook hooksNode "PostToolUse" (Some "Bash") None command
            let addedPostToolUseFailure = ensureEventHook hooksNode "PostToolUseFailure" (Some "Bash") None command
            let changedRecall =
                if recall then ensureEventHook hooksNode "UserPromptSubmit" None (Some 5) command
                else
                    let mutable existing : JsonNode = null
                    if hooksNode.TryGetPropertyValue("UserPromptSubmit", &existing) then
                        match existing with
                        | :? JsonArray as entries ->
                            let kept, removed = removeCommandFromEntries entries command
                            if removed then
                                if kept.Count = 0 then hooksNode.Remove("UserPromptSubmit") |> ignore
                                else hooksNode.["UserPromptSubmit"] <- kept
                            removed
                        | _ -> false
                    else false
            let changed = addedPostToolUse || addedPostToolUseFailure || changedRecall
            if changed then
                let dir = Path.GetDirectoryName(Path.GetFullPath settingsPath)
                if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory(dir) |> ignore
                let options = JsonSerializerOptions(WriteIndented = true)
                File.WriteAllText(settingsPath, root.ToJsonString(options) + Environment.NewLine)
            Ok changed
        with ex ->
            Error ex.Message

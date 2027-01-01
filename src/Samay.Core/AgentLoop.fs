namespace Samay.Core

open System
open System.Diagnostics
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks

/// The provider-agnostic agent loop: memory retrieval -> LLM -> tool calls -> final answer.
/// Tool calling uses a text JSON protocol so it works with small local models that lack
/// native function-calling support.
module AgentLoop =

    let private tryReadArguments (el: JsonElement) : Map<string, string> =
        if el.ValueKind <> JsonValueKind.Object then Map.empty
        else
            el.EnumerateObject()
            |> Seq.map (fun p ->
                let v =
                    match p.Value.ValueKind with
                    | JsonValueKind.String -> p.Value.GetString()
                    | JsonValueKind.Null -> ""
                    | JsonValueKind.True -> "true"
                    | JsonValueKind.False -> "false"
                    | _ -> p.Value.GetRawText()
                p.Name, v)
            |> Map.ofSeq

    /// Extract the first JSON object of the form {"tool":"name","arguments":{...}} from model output.
    let tryParseToolCall (text: string) : ToolCall option =
        if String.IsNullOrEmpty text then None
        else
            let mutable found : ToolCall option = None
            let mutable startIdx = text.IndexOf('{')
            while found.IsNone && startIdx >= 0 do
                let mutable depth = 0
                let mutable j = startIdx
                let mutable inString = false
                let mutable escaped = false
                let mutable endIdx = -1
                while endIdx < 0 && j < text.Length do
                    let c = text.[j]
                    if inString then
                        if escaped then escaped <- false
                        elif c = '\\' then escaped <- true
                        elif c = '"' then inString <- false
                    else
                        match c with
                        | '"' -> inString <- true
                        | '{' -> depth <- depth + 1
                        | '}' ->
                            depth <- depth - 1
                            if depth = 0 then endIdx <- j
                        | _ -> ()
                    j <- j + 1
                if endIdx > startIdx then
                    try
                        use doc = JsonDocument.Parse(text.Substring(startIdx, endIdx - startIdx + 1))
                        let root = doc.RootElement
                        if root.ValueKind = JsonValueKind.Object then
                            match root.TryGetProperty("tool") with
                            | true, toolEl when toolEl.ValueKind = JsonValueKind.String ->
                                let name = toolEl.GetString()
                                let args =
                                    match root.TryGetProperty("arguments") with
                                    | true, a -> tryReadArguments a
                                    | _ -> Map.empty
                                if not (String.IsNullOrWhiteSpace name) then
                                    found <- Some { Name = name; Arguments = args }
                            | _ -> ()
                    with _ -> ()
                startIdx <- text.IndexOf('{', startIdx + 1)
            found

    /// Build the system prompt describing the tool protocol.
    let buildSystemPrompt (tools: ToolSchema list) (memoryContext: string) : string =
        let sb = StringBuilder()
        sb.AppendLine("You are Samay, a careful local-first software engineering agent.") |> ignore
        sb.AppendLine("You work inside a single project workspace and use tools to inspect and modify it.") |> ignore
        sb.AppendLine() |> ignore
        sb.AppendLine("Rules:") |> ignore
        sb.AppendLine("- Use tools rather than guessing about file contents.") |> ignore
        sb.AppendLine("- Read a file before editing it.") |> ignore
        sb.AppendLine("- Keep answers concise and grounded in tool output.") |> ignore
        sb.AppendLine() |> ignore
        sb.AppendLine("Available tools:") |> ignore
        if tools.IsEmpty then
            sb.AppendLine("- (no tools available)") |> ignore
        else
            for t in tools do
                let args =
                    t.Parameters
                    |> List.map (fun p -> sprintf "%s%s: %s" p.Name (if p.Required then "" else " (optional)") p.Description)
                    |> String.concat "; "
                sb.AppendLine(sprintf "- %s(%s) - %s" t.Name args t.Description) |> ignore
        sb.AppendLine() |> ignore
        sb.AppendLine("""To call a tool, reply with ONLY one JSON object, for example: {"tool":"fs_read","arguments":{"path":"README.md"}}""") |> ignore
        sb.AppendLine("When you can answer without another tool call, reply with plain text and do not include a tool JSON object.") |> ignore
        if not (String.IsNullOrEmpty memoryContext) then
            sb.AppendLine() |> ignore
            sb.AppendLine("Relevant project memory (including known failed attempts and workflows; use it if useful, do not quote blindly):") |> ignore
            sb.AppendLine(memoryContext) |> ignore
        sb.ToString()

    /// Format memory search hits into a bounded context block.
    let formatMemoryContext (maxChars: int) (hits: MemoryHit list) : string =
        if List.isEmpty hits then ""
        else
            let sb = StringBuilder()
            let mutable used = 0
            for h in hits do
                if used < maxChars then
                    let content =
                        if h.Record.Content.Length > 600 then h.Record.Content.Substring(0, 600) + "..."
                        else h.Record.Content
                    let line = sprintf "- [%s] %s (project %s): %s" h.Record.Kind h.Record.Title h.Record.ProjectId content
                    sb.AppendLine(line) |> ignore
                    used <- used + line.Length
            sb.ToString().Trim()

    /// Dependencies of the agent loop.
    type AgentLoopDeps = {
        Llm: ILLMClient
        Tools: ToolRegistry
        Memory: IMemoryStore option
        Learning: ILearningStore option
        Audit: IAuditLog option
        Settings: AgentSettings
        Temperature: float
        /// The longest answer in tokens. None leaves it to the model server.
        MaxTokens: int option
    }

    let private audit (deps: AgentLoopDeps) (projectId: string) (action: string) (resource: string) (outcome: string) (detail: string) =
        task {
            match deps.Audit with
            | Some log ->
                try
                    do! log.WriteAsync(
                            { Timestamp = DateTimeOffset.UtcNow
                              Actor = "agent"
                              Action = action
                              Resource = resource
                              Outcome = outcome
                              Detail = projectId + ": " + detail },
                            CancellationToken.None)
                with _ -> ()
            | None -> ()
        }

    /// Run one agent request to completion, invoking onStep for each lifecycle event.
    let runAsync (deps: AgentLoopDeps) (request: AgentRequest) (onStep: AgentStep -> unit) (ct: CancellationToken) : Task<AgentRunResult> = task {
        let sw = Stopwatch.StartNew()
        let steps = ResizeArray<AgentStep>()
        let emit step =
            steps.Add step
            try onStep step with _ -> ()
        let maxSteps = if request.MaxSteps > 0 then request.MaxSteps else deps.Settings.MaxSteps
        let workingDir = request.WorkingDirectory |> Option.defaultValue (IO.Directory.GetCurrentDirectory())
        let ctx = {
            ProjectId = request.ProjectId
            WorkingDirectory = workingDir
            AllowWrite = request.AllowWrite
            AllowShell = request.AllowShell
            CancellationToken = ct
        }
        try
            let! memoryContext =
                task {
                    if not request.UseMemory || String.IsNullOrWhiteSpace request.Prompt then
                        return ""
                    else
                        let mutable hits : MemoryHit list = []
                        match deps.Memory with
                        | Some store ->
                            try
                                let! found =
                                    store.SearchAsync(
                                        { Query = request.Prompt; ProjectId = Some request.ProjectId; Kind = None; Limit = 5 },
                                        ct)
                                hits <- found
                            with _ -> ()
                        | None -> ()
                        let mutable failures : FailureRecord list = []
                        let mutable workflows : WorkflowRecord list = []
                        let mutable failureSolutions : (FailureRecord * WorkflowRecord option) list = []
                        match deps.Learning with
                        | Some learning ->
                            try
                                let! found = learning.SearchFailuresAsync(request.Prompt, Some request.ProjectId, 5, ct)
                                failures <- found
                            with _ -> ()
                            try
                                let! found = learning.SearchWorkflowsAsync(request.Prompt, Some request.ProjectId, 5, ct)
                                workflows <- found
                            with _ -> ()
                            if not failures.IsEmpty then
                                try
                                    let! resolved = Formatting.resolveFailureWorkflowsAsync learning failures ct
                                    failureSolutions <- resolved
                                with _ ->
                                    failureSolutions <- failures |> List.map (fun failure -> failure, None)
                        | None -> ()
                        if hits.IsEmpty && failures.IsEmpty && workflows.IsEmpty then
                            return ""
                        else
                            let context = Formatting.formatContextWithSolutions hits workflows failureSolutions
                            let maxChars = if deps.Settings.MaxContextChars > 0 then deps.Settings.MaxContextChars else 12000
                            if context.Length > maxChars then
                                return context.Substring(0, maxChars) + "\n..."
                            else
                                return context
                }
            let messages = ResizeArray<ChatMessage>()
            messages.Add({ Role = "system"; Content = buildSystemPrompt deps.Tools.Schemas memoryContext })
            messages.Add({ Role = "user"; Content = request.Prompt })
            let mutable finalAnswer: string option = None
            let mutable failed: string option = None
            let mutable step = 0
            while finalAnswer.IsNone && failed.IsNone && step < maxSteps && not ct.IsCancellationRequested do
                step <- step + 1
                let! completion =
                    deps.Llm.CompleteAsync(
                        { Messages = List.ofSeq messages
                          Tools = deps.Tools.Schemas
                          Temperature = deps.Temperature
                          MaxTokens = deps.MaxTokens },
                        ct)
                let content = if isNull completion.Content then "" else completion.Content
                match tryParseToolCall content with
                | Some call ->
                    emit (AgentStep.ToolInvoked(call.Name, call.Arguments))
                    do! audit deps request.ProjectId "tool.invoke" call.Name "attempted" (sprintf "%A" call.Arguments)
                    let! result = deps.Tools.InvokeAsync(call.Name, call.Arguments, ctx)
                    emit (AgentStep.ToolCompleted(call.Name, result.Output, result.IsError))
                    do! audit deps request.ProjectId "tool.invoke" call.Name (if result.IsError then "error" else "ok")
                            (if result.Output.Length > 500 then result.Output.Substring(0, 500) else result.Output)
                    messages.Add({ Role = "assistant"; Content = content })
                    let truncated =
                        if result.Output.Length > 8000 then result.Output.Substring(0, 8000) + "\n...[truncated]"
                        else result.Output
                    let toolMsg =
                        if result.IsError then
                            sprintf "Tool '%s' returned an error:\n%s\n\nFix the arguments or choose another approach. Reply with a JSON tool call or your final answer." call.Name truncated
                        else
                            sprintf "Tool '%s' result:\n%s\n\nReply with a JSON tool call or your final answer." call.Name truncated
                    messages.Add({ Role = "user"; Content = toolMsg })
                | None ->
                    finalAnswer <- Some (if String.IsNullOrWhiteSpace content then "(empty response)" else content.Trim())
            match finalAnswer with
            | Some answer ->
                emit (AgentStep.Final answer)
                sw.Stop()
                return { Answer = answer; Steps = List.ofSeq steps; Succeeded = true; Error = None; Model = deps.Llm.Model; Duration = sw.Elapsed }
            | None ->
                let err =
                    if ct.IsCancellationRequested then "Cancelled"
                    elif step >= maxSteps then sprintf "Agent exceeded maximum steps (%d) without a final answer" maxSteps
                    else "Agent failed"
                emit (AgentStep.Failed err)
                sw.Stop()
                return { Answer = ""; Steps = List.ofSeq steps; Succeeded = false; Error = Some err; Model = deps.Llm.Model; Duration = sw.Elapsed }
        with ex ->
            let err =
                match ex with
                | :? OperationCanceledException -> "Cancelled"
                | _ -> ex.Message
            emit (AgentStep.Failed err)
            sw.Stop()
            return { Answer = ""; Steps = List.ofSeq steps; Succeeded = false; Error = Some err; Model = deps.Llm.Model; Duration = sw.Elapsed }
    }

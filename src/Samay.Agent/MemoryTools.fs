namespace Samay.Agent

open System.Threading.Tasks
open Samay.Core

/// Memory-facing tools exposed to the agent, scoped to the current project via ToolContext.
module MemoryTools =

    let private tryInt (s: string) =
        match System.Int32.TryParse(s.Trim()) with
        | true, n -> Some n
        | _ -> None

    let private tryFloat (s: string) =
        match System.Double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture) with
        | true, v -> Some v
        | _ -> None

    let private tryInt64 (s: string) =
        match System.Int64.TryParse(s.Trim()) with
        | true, n -> Some n
        | _ -> None

    let private splitTags (s: string) =
        s.Split([| ','; ';' |], System.StringSplitOptions.RemoveEmptyEntries)
        |> Array.map (fun x -> x.Trim())
        |> Array.filter (fun x -> x <> "")
        |> List.ofArray

    type private StoreMemoryTool(memory: IMemoryStore) =
        interface ITool with
            member _.Schema = {
                Name = "memory_store"
                Description = "Store a durable note, decision, or finding in the current project's long-term memory."
                Parameters = [
                    { Name = "title"; Type = "string"; Description = "Short title"; Required = true }
                    { Name = "content"; Type = "string"; Description = "Memory content"; Required = true }
                    { Name = "kind"; Type = "string"; Description = "Kind of memory: note, decision, code, bug, architecture (default note)"; Required = false }
                    { Name = "tags"; Type = "string"; Description = "Comma-separated tags"; Required = false }
                    { Name = "importance"; Type = "number"; Description = "Importance 0.0-1.0 (default 0.5)"; Required = false }
                ]
            }
            member _.ExecuteAsync(args, ctx) = task {
                match Map.tryFind "title" args, Map.tryFind "content" args with
                | Some title, Some content when not (System.String.IsNullOrWhiteSpace title) && not (System.String.IsNullOrWhiteSpace content) ->
                    let kind = Map.tryFind "kind" args |> Option.defaultValue "note"
                    let tags =
                        match Map.tryFind "tags" args with
                        | Some t -> t.Split([| ',' |], System.StringSplitOptions.RemoveEmptyEntries) |> Array.map (fun x -> x.Trim()) |> List.ofArray
                        | None -> []
                    let importance =
                        match Map.tryFind "importance" args with
                        | Some s -> tryFloat s |> Option.defaultValue 0.5
                        | None -> 0.5
                    let record = {
                        Id = System.Guid.NewGuid().ToString("N")
                        ProjectId = ctx.ProjectId
                        Kind = kind
                        Title = title
                        Content = content
                        Tags = tags
                        Importance = importance
                        CreatedAt = System.DateTimeOffset.UtcNow
                    }
                    let! stored = memory.StoreAsync(record, ctx.CancellationToken)
                    return { Output = sprintf "Stored memory %s (%s)" stored.Id stored.Title; IsError = false }
                | _ ->
                    return { Output = "memory_store requires non-empty 'title' and 'content'"; IsError = true }
            }

    type private SearchMemoryTool(memory: IMemoryStore) =
        interface ITool with
            member _.Schema = {
                Name = "memory_search"
                Description = "Search the current project's long-term memory."
                Parameters = [
                    { Name = "query"; Type = "string"; Description = "What to search for"; Required = true }
                    { Name = "limit"; Type = "integer"; Description = "Max results (default 5)"; Required = false }
                ]
            }
            member _.ExecuteAsync(args, ctx) = task {
                match Map.tryFind "query" args with
                | Some query when not (System.String.IsNullOrWhiteSpace query) ->
                    let limit =
                        match Map.tryFind "limit" args with
                        | Some s -> match tryInt s with | Some n when n > 0 -> min n 50 | _ -> 5
                        | None -> 5
                    let! hits = memory.SearchAsync({ Query = query; ProjectId = Some ctx.ProjectId; Kind = None; Limit = limit }, ctx.CancellationToken)
                    return { Output = Formatting.formatMemoryHits hits; IsError = false }
                | _ ->
                    return { Output = "memory_search requires 'query'"; IsError = true }
            }

    type private SearchWorkflowsTool(learning: ILearningStore) =
        interface ITool with
            member _.Schema = {
                Name = "workflow_search"
                Description = "Search previously recorded workflows for similar tasks in this project."
                Parameters = [
                    { Name = "query"; Type = "string"; Description = "Task or problem description"; Required = true }
                    { Name = "limit"; Type = "integer"; Description = "Max results (default 3)"; Required = false }
                ]
            }
            member _.ExecuteAsync(args, ctx) = task {
                match Map.tryFind "query" args with
                | Some query when not (System.String.IsNullOrWhiteSpace query) ->
                    let limit =
                        match Map.tryFind "limit" args with
                        | Some s -> match tryInt s with | Some n when n > 0 -> min n 20 | _ -> 3
                        | None -> 3
                    let! workflows = learning.SearchWorkflowsAsync(query, Some ctx.ProjectId, limit, ctx.CancellationToken)
                    return { Output = Formatting.formatWorkflows workflows; IsError = false }
                | _ ->
                    return { Output = "workflow_search requires 'query'"; IsError = true }
            }

    type private SearchFailuresTool(learning: ILearningStore) =
        interface ITool with
            member _.Schema = {
                Name = "failure_search"
                Description = "Search failed attempts in this project. Use before trying a fix, so you do not repeat one that already failed."
                Parameters = [
                    { Name = "query"; Type = "string"; Description = "Error text, approach or task description"; Required = true }
                    { Name = "limit"; Type = "integer"; Description = "Max results (default 3)"; Required = false }
                ]
            }
            member _.ExecuteAsync(args, ctx) = task {
                match Map.tryFind "query" args with
                | Some query when not (System.String.IsNullOrWhiteSpace query) ->
                    let limit =
                        match Map.tryFind "limit" args with
                        | Some s -> match tryInt s with | Some n when n > 0 -> min n 20 | _ -> 3
                        | None -> 3
                    let! failures = learning.SearchFailuresAsync(query, Some ctx.ProjectId, limit, ctx.CancellationToken)
                    let! withSolutions = Formatting.resolveFailureWorkflowsAsync learning failures ctx.CancellationToken
                    return { Output = (if withSolutions.IsEmpty then "No matching failures." else Formatting.formatFailuresWithSolutions withSolutions); IsError = false }
                | _ ->
                    return { Output = "failure_search requires 'query'"; IsError = true }
            }

    type private RecordWorkflowTool(learning: ILearningStore) =
        interface ITool with
            member _.Schema = {
                Name = "workflow_record"
                Description = "Record a task workflow (plan and outcome) for this project. It counts as verified only when evidence is supplied."
                Parameters = [
                    { Name = "title"; Type = "string"; Description = "Task title"; Required = true }
                    { Name = "description"; Type = "string"; Description = "Task description"; Required = false }
                    { Name = "plan"; Type = "string"; Description = "Plan or approach followed"; Required = true }
                    { Name = "result"; Type = "string"; Description = "Outcome or final solution"; Required = false }
                    { Name = "evidence"; Type = "string"; Description = "What proved it worked, such as a passing test run or commit"; Required = false }
                    { Name = "tags"; Type = "string"; Description = "Comma-separated tags"; Required = false }
                    { Name = "resolves_failure_id"; Type = "integer"; Description = "Id of a failure this workflow solved"; Required = false }
                ]
            }
            member _.ExecuteAsync(args, ctx) = task {
                match Map.tryFind "title" args, Map.tryFind "plan" args with
                | Some title, Some plan when not (System.String.IsNullOrWhiteSpace title) && not (System.String.IsNullOrWhiteSpace plan) ->
                    let evidence = Map.tryFind "evidence" args |> Option.defaultValue "" |> fun s -> s.Trim()
                    let workflow = {
                        Id = 0L
                        ProjectId = ctx.ProjectId
                        Title = title
                        Description = Map.tryFind "description" args |> Option.defaultValue ""
                        Plan = plan
                        Result = Map.tryFind "result" args |> Option.defaultValue ""
                        Tags = Map.tryFind "tags" args |> Option.map splitTags |> Option.defaultValue []
                        Verified = not (System.String.IsNullOrWhiteSpace evidence)
                        Evidence = evidence
                        CreatedAt = System.DateTimeOffset.UtcNow
                    }
                    let! saved = learning.RecordWorkflowAsync(workflow, ctx.CancellationToken)
                    let status = if saved.Verified then "verified" else "unverified: no evidence given"
                    match Map.tryFind "resolves_failure_id" args |> Option.bind tryInt64 |> Option.filter (fun n -> n > 0L) with
                    | Some failureId ->
                        let! linked = learning.LinkFailureToWorkflowAsync(failureId, saved.Id, ctx.CancellationToken)
                        if linked then
                            return { Output = sprintf "Recorded workflow #%d (%s): %s and linked failure #%d" saved.Id status saved.Title failureId; IsError = false }
                        else
                            return { Output = sprintf "Recorded workflow #%d (%s): %s; failure #%d was not found in the same project and was not linked" saved.Id status saved.Title failureId; IsError = false }
                    | None ->
                        return { Output = sprintf "Recorded workflow #%d (%s): %s" saved.Id status saved.Title; IsError = false }
                | _ ->
                    return { Output = "workflow_record requires non-empty 'title' and 'plan'"; IsError = true }
            }

    type private RecordFailureTool(learning: ILearningStore) =
        interface ITool with
            member _.Schema = {
                Name = "failure_record"
                Description = "Record a failed attempt (what was tried and why it failed) so future runs can avoid repeating it."
                Parameters = [
                    { Name = "title"; Type = "string"; Description = "Short title"; Required = true }
                    { Name = "description"; Type = "string"; Description = "What was being attempted"; Required = false }
                    { Name = "error"; Type = "string"; Description = "Why it failed"; Required = true }
                    { Name = "attempt"; Type = "string"; Description = "The failing attempt, code or command"; Required = false }
                ]
            }
            member _.ExecuteAsync(args, ctx) = task {
                match Map.tryFind "title" args, Map.tryFind "error" args with
                | Some title, Some error when not (System.String.IsNullOrWhiteSpace title) && not (System.String.IsNullOrWhiteSpace error) ->
                    let failure = {
                        Id = 0L
                        ProjectId = ctx.ProjectId
                        Title = title
                        Description = Map.tryFind "description" args |> Option.defaultValue ""
                        Error = error
                        Attempt = Map.tryFind "attempt" args |> Option.defaultValue ""
                        CreatedAt = System.DateTimeOffset.UtcNow
                        ResolvedByWorkflowId = None
                    }
                    let! saved = learning.RecordFailureAsync(failure, ctx.CancellationToken)
                    return { Output = sprintf "Recorded failure #%d: %s" saved.Id saved.Title; IsError = false }
                | _ ->
                    return { Output = "failure_record requires non-empty 'title' and 'error'"; IsError = true }
            }

    type private FailureLinkTool(learning: ILearningStore) =
        interface ITool with
            member _.Schema = {
                Name = "failure_link"
                Description = "Link a recorded failure to the workflow that solved it."
                Parameters = [
                    { Name = "failure_id"; Type = "integer"; Description = "Id of the failed attempt"; Required = true }
                    { Name = "workflow_id"; Type = "integer"; Description = "Id of the workflow that solved it"; Required = true }
                ]
            }
            member _.ExecuteAsync(args, ctx) = task {
                match Map.tryFind "failure_id" args |> Option.bind tryInt64, Map.tryFind "workflow_id" args |> Option.bind tryInt64 with
                | Some failureId, Some workflowId when failureId > 0L && workflowId > 0L ->
                    let! linked = (ProjectScope.learning ctx.ProjectId learning).LinkFailureToWorkflowAsync(failureId, workflowId, ctx.CancellationToken)
                    if linked then
                        return { Output = sprintf "Linked failure #%d to workflow #%d" failureId workflowId; IsError = false }
                    else
                        return { Output = sprintf "Failure #%d or workflow #%d was not found in the same project" failureId workflowId; IsError = true }
                | _ ->
                    return { Output = "failure_link requires positive integer 'failure_id' and 'workflow_id'"; IsError = true }
            }

    /// Tools bound to the agent's memory and learning stores.
    let create (memory: IMemoryStore) (learning: ILearningStore) : ITool list =
        [
            StoreMemoryTool(memory) :> ITool
            SearchMemoryTool(memory) :> ITool
            RecordWorkflowTool(learning) :> ITool
            SearchWorkflowsTool(learning) :> ITool
            RecordFailureTool(learning) :> ITool
            SearchFailuresTool(learning) :> ITool
            FailureLinkTool(learning) :> ITool
        ]

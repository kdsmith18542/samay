namespace Samay.Mcp

open System
open System.Threading
open System.Threading.Tasks
open Samay.Core

/// An MCP tool: JSON schema plus an async handler.
type McpTool = {
    Schema: ToolSchema
    Handler: Map<string, string> -> CancellationToken -> Task<ToolResult>
}

/// Memory and workflow tools exposed over MCP.
module McpTools =

    let private p (name: string) (typ: string) (desc: string) (required: bool) : ToolParameter =
        { Name = name; Type = typ; Description = desc; Required = required }

    let private tryInt (s: string) =
        match Int32.TryParse(s.Trim()) with
        | true, n -> Some n
        | _ -> None

    let private tryInt64 (s: string) =
        match Int64.TryParse(s.Trim()) with
        | true, n -> Some n
        | _ -> None

    let private tryFloat (s: string) =
        match Double.TryParse(s.Trim(), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture) with
        | true, v -> Some v
        | _ -> None

    let private isTrue (s: string) =
        let trimmed = s.Trim()
        trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) || trimmed = "1"

    let private splitTags (s: string) =
        s.Split([| ','; ';' |], StringSplitOptions.RemoveEmptyEntries)
        |> Array.map (fun x -> x.Trim())
        |> Array.filter (fun x -> x <> "")
        |> List.ofArray

    let private projectOf (args: Map<string, string>) =
        match Map.tryFind "projectId" args with
        | Some p when not (String.IsNullOrWhiteSpace p) -> p.Trim()
        | _ -> "default"

    let private limitOf (name: string) (defaultValue: int) (maxValue: int) (args: Map<string, string>) =
        match Map.tryFind name args with
        | Some s ->
            match tryInt s with
            | Some n when n > 0 -> min n maxValue
            | _ -> defaultValue
        | None -> defaultValue

    let private ok (text: string) = { Output = text; IsError = false }
    let private fail (text: string) = { Output = text; IsError = true }

    /// Build the MCP tool list backed by the given memory, learning and stats stores.
    let create (memory: IMemoryStore) (learning: ILearningStore) (stats: IStatsStore) : McpTool list =
        [
            {
                Schema = {
                    Name = "memory_store"
                    Description = "Store a durable memory (note, decision, architecture fact, bug finding, code snippet) in the Samay Brain. Memories persist across sessions and are searchable."
                    Parameters = [
                        p "title" "string" "Short title" true
                        p "content" "string" "Memory content" true
                        p "projectId" "string" "Project identifier (default 'default')" false
                        p "kind" "string" "Memory kind: note, decision, code, bug, architecture (default note)" false
                        p "tags" "string" "Comma-separated tags" false
                        p "importance" "number" "Importance 0.0-1.0 (default 0.5)" false
                    ]
                }
                Handler = fun args ct -> task {
                    let importance =
                        match Map.tryFind "importance" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)) with
                        | Some s -> tryFloat s |> Option.defaultValue 0.5
                        | None -> 0.5
                    match Map.tryFind "title" args, Map.tryFind "content" args with
                    | _ when not (Double.IsFinite importance) -> return fail "memory_store requires 'importance' to be a number from 0.0 to 1.0"
                    | Some title, Some content when not (String.IsNullOrWhiteSpace title) && not (String.IsNullOrWhiteSpace content) ->
                        let record = {
                            Id = Guid.NewGuid().ToString("N")
                            ProjectId = projectOf args
                            Kind = Map.tryFind "kind" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)) |> Option.defaultValue "note"
                            Title = title
                            Content = content
                            Tags = match Map.tryFind "tags" args with Some t -> splitTags t | None -> []
                            Importance = importance
                            CreatedAt = DateTimeOffset.UtcNow
                        }
                        let! stored = memory.StoreAsync(record, ct)
                        return ok (sprintf "Stored memory id=%s project=%s title=%s" stored.Id stored.ProjectId stored.Title)
                    | _ -> return fail "memory_store requires non-empty 'title' and 'content'"
                }
            }
            {
                Schema = {
                    Name = "memory_search"
                    Description = "Search the Samay Brain for memories relevant to a query (hybrid vector + keyword search)."
                    Parameters = [
                        p "query" "string" "Search query or description of what you need" true
                        p "projectId" "string" "Restrict to a project" false
                        p "kind" "string" "Restrict to a memory kind" false
                        p "limit" "integer" "Max results (default 8, max 50)" false
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "query" args with
                    | Some query when not (String.IsNullOrWhiteSpace query) ->
                        let queryObj = {
                            Query = query
                            ProjectId = Map.tryFind "projectId" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
                            Kind = Map.tryFind "kind" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
                            Limit = limitOf "limit" 8 50 args
                        }
                        let! hits = memory.SearchAsync(queryObj, ct)
                        return ok (Formatting.formatMemoryHits hits)
                    | _ -> return fail "memory_search requires 'query'"
                }
            }
            {
                Schema = {
                    Name = "memory_recent"
                    Description = "List the most recently stored memories. Indexed files and chunks are left out unless includeIndex is true."
                    Parameters = [
                        p "projectId" "string" "Restrict to a project" false
                        p "kind" "string" "Restrict to a memory kind" false
                        p "limit" "integer" "Max results (default 10, max 100)" false
                        p "includeIndex" "boolean" "Include indexed files and chunks (default false)" false
                    ]
                }
                Handler = fun args ct -> task {
                    let projectId = Map.tryFind "projectId" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
                    let kind = Map.tryFind "kind" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)) |> Option.map (fun s -> s.Trim())
                    let includeIndex = Map.tryFind "includeIndex" args |> Option.exists isTrue
                    let limit = limitOf "limit" 10 100 args
                    let! records =
                        match kind with
                        | Some selected -> memory.RecentFilteredAsync(projectId, Some selected, [], limit, ct)
                        | None when includeIndex -> memory.RecentAsync(projectId, limit, ct)
                        | None -> memory.RecentExcludingKindsAsync(projectId, MemoryKinds.indexKinds, limit, ct)
                    if records.IsEmpty then return ok "No memories stored yet."
                    else return ok (records |> List.map Formatting.formatMemoryRecord |> String.concat "\n\n")
                }
            }
            {
                Schema = {
                    Name = "memory_get"
                    Description = "Fetch a single memory by its id."
                    Parameters = [ p "id" "string" "Memory id" true ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "id" args with
                    | Some id when not (String.IsNullOrWhiteSpace id) ->
                        let! record = memory.GetAsync(id.Trim(), ct)
                        match record with
                        | Some r -> return ok (Formatting.formatMemoryRecord r)
                        | None -> return fail (sprintf "Memory not found: %s" id)
                    | _ -> return fail "memory_get requires 'id'"
                }
            }
            {
                Schema = {
                    Name = "memory_delete"
                    Description = "Delete a memory by id."
                    Parameters = [ p "id" "string" "Memory id" true ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "id" args with
                    | Some id when not (String.IsNullOrWhiteSpace id) ->
                        let! deleted = memory.DeleteAsync(id.Trim(), ct)
                        return ok (if deleted then sprintf "Deleted memory %s" id else sprintf "Memory not found: %s" id)
                    | _ -> return fail "memory_delete requires 'id'"
                }
            }
            {
                Schema = {
                    Name = "workflow_record"
                    Description = "Record a task workflow (plan + outcome) so future similar tasks can reuse it. A workflow only counts as verified when you supply evidence that it worked."
                    Parameters = [
                        p "title" "string" "Task title" true
                        p "description" "string" "Task description" true
                        p "plan" "string" "Plan or approach that was followed" true
                        p "result" "string" "Outcome / final solution" true
                        p "projectId" "string" "Project identifier (default 'default')" false
                        p "tags" "string" "Comma-separated tags" false
                        p "evidence" "string" "What proved it worked: passing test run, commit hash, or command output. Leave out if unproven." false
                        p "verified" "boolean" "Set false if it did not work (default true when evidence is given)" false
                        p "resolvesFailureId" "integer" "Id of a recorded failure that this workflow solved; links the failure to this workflow" false
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "title" args, Map.tryFind "description" args, Map.tryFind "plan" args, Map.tryFind "result" args with
                    | Some title, Some description, Some plan, Some result
                        when not (String.IsNullOrWhiteSpace title) && not (String.IsNullOrWhiteSpace plan) ->
                        let verified =
                            match Map.tryFind "verified" args with
                            | Some s -> not (s.Trim().Equals("false", StringComparison.OrdinalIgnoreCase))
                            | None -> true
                        let wf = {
                            Id = 0L
                            ProjectId = projectOf args
                            Title = title
                            Description = description
                            Plan = plan
                            Result = result
                            Tags = match Map.tryFind "tags" args with Some t -> splitTags t | None -> []
                            Verified = verified
                            Evidence = Map.tryFind "evidence" args |> Option.defaultValue ""
                            CreatedAt = DateTimeOffset.UtcNow
                        }
                        let! saved = learning.RecordWorkflowAsync(wf, ct)
                        let status =
                            if saved.Verified then "verified"
                            elif verified then "unverified: no evidence given"
                            else "unverified"
                        let resolvesFailureId =
                            Map.tryFind "resolvesFailureId" args
                            |> Option.bind tryInt
                            |> Option.filter (fun n -> n > 0)
                        match resolvesFailureId with
                        | Some failureId ->
                            let! linked = learning.LinkFailureToWorkflowAsync(failureId, saved.Id, ct)
                            if linked then
                                return ok (sprintf "Recorded workflow #%d (%s): %s and linked failure #%d" saved.Id status saved.Title failureId)
                            else
                                return ok (sprintf "Recorded workflow #%d (%s): %s; failure #%d was not found in the same project and was not linked" saved.Id status saved.Title failureId)
                        | None ->
                            return ok (sprintf "Recorded workflow #%d (%s): %s" saved.Id status saved.Title)
                    | _ -> return fail "workflow_record requires 'title', 'description', 'plan' and 'result'"
                }
            }
            {
                Schema = {
                    Name = "workflow_get"
                    Description = "Fetch a single workflow by its id."
                    Parameters = [
                        p "id" "integer" "Workflow id" true
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "id" args |> Option.bind tryInt64 with
                    | Some id when id > 0L ->
                        let! workflow = learning.GetWorkflowAsync(id, ct)
                        match workflow with
                        | Some record -> return ok (Formatting.formatWorkflow record)
                        | None -> return fail (sprintf "Workflow not found: %d" id)
                    | _ -> return fail "workflow_get requires a positive integer 'id'"
                }
            }
            {
                Schema = {
                    Name = "workflow_search"
                    Description = "Search recorded workflows and past solutions for similar tasks."
                    Parameters = [
                        p "query" "string" "Task or problem description" true
                        p "projectId" "string" "Restrict to a project" false
                        p "limit" "integer" "Max results (default 5, max 20)" false
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "query" args with
                    | Some query when not (String.IsNullOrWhiteSpace query) ->
                        let projectId = Map.tryFind "projectId" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
                        let! items = learning.SearchWorkflowsAsync(query, projectId, limitOf "limit" 5 20 args, ct)
                        return ok (Formatting.formatWorkflows items)
                    | _ -> return fail "workflow_search requires 'query'"
                }
            }
            {
                Schema = {
                    Name = "failure_record"
                    Description = "Record a failed attempt (what was tried and why it failed) so future work can avoid repeating it."
                    Parameters = [
                        p "title" "string" "Short title" true
                        p "description" "string" "What was being attempted" true
                        p "error" "string" "Why it failed" true
                        p "attempt" "string" "The failing attempt/code/command" true
                        p "projectId" "string" "Project identifier (default 'default')" false
                        p "resolvedByWorkflowId" "integer" "Id of a workflow that already solved this failure" false
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "title" args, Map.tryFind "description" args, Map.tryFind "error" args, Map.tryFind "attempt" args with
                    | Some title, Some description, Some error, Some attempt when not (String.IsNullOrWhiteSpace title) ->
                        let projectId = projectOf args
                        let resolvedBy =
                            match Map.tryFind "resolvedByWorkflowId" args with
                            | Some s when not (String.IsNullOrWhiteSpace s) ->
                                match tryInt64 s with
                                | Some id when id > 0L -> Ok (Some id)
                                | _ -> Error "resolvedByWorkflowId must be a positive integer"
                            | _ -> Ok None
                        match resolvedBy with
                        | Error message -> return fail message
                        | Ok None ->
                            let f = {
                                Id = 0L
                                ProjectId = projectId
                                Title = title
                                Description = description
                                Error = error
                                Attempt = attempt
                                CreatedAt = DateTimeOffset.UtcNow
                                ResolvedByWorkflowId = None
                            }
                            let! saved = learning.RecordFailureAsync(f, ct)
                            return ok (sprintf "Recorded failure #%d: %s" saved.Id saved.Title)
                        | Ok (Some workflowId) ->
                            let! workflow = learning.GetWorkflowAsync(workflowId, ct)
                            match workflow with
                            | None -> return fail (sprintf "Workflow not found: %d" workflowId)
                            | Some record when record.ProjectId <> projectId ->
                                return fail (sprintf "Workflow #%d belongs to project '%s', not '%s'" workflowId record.ProjectId projectId)
                            | Some _ ->
                                let f = {
                                    Id = 0L
                                    ProjectId = projectId
                                    Title = title
                                    Description = description
                                    Error = error
                                    Attempt = attempt
                                    CreatedAt = DateTimeOffset.UtcNow
                                    ResolvedByWorkflowId = Some workflowId
                                }
                                let! saved = learning.RecordFailureAsync(f, ct)
                                return ok (sprintf "Recorded failure #%d: %s and linked workflow #%d" saved.Id saved.Title workflowId)
                    | _ -> return fail "failure_record requires 'title', 'description', 'error' and 'attempt'"
                }
            }
            {
                Schema = {
                    Name = "failure_search"
                    Description = "Search recorded failed attempts by error message, approach or task. Use before trying a fix, so you do not repeat one that already failed."
                    Parameters = [
                        p "query" "string" "Error text, approach or task description" true
                        p "projectId" "string" "Restrict to a project" false
                        p "limit" "integer" "Max results (default 5, max 20)" false
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "query" args with
                    | Some query when not (String.IsNullOrWhiteSpace query) ->
                        let projectId = Map.tryFind "projectId" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
                        let! items = learning.SearchFailuresAsync(query, projectId, limitOf "limit" 5 20 args, ct)
                        let! withSolutions = Formatting.resolveFailureWorkflowsAsync learning items ct
                        return ok (if withSolutions.IsEmpty then "No matching failures." else Formatting.formatFailuresWithSolutions withSolutions)
                    | _ -> return fail "failure_search requires 'query'"
                }
            }
            {
                Schema = {
                    Name = "failure_get"
                    Description = "Fetch a single failed attempt by its id, including the workflow that solved it when linked."
                    Parameters = [
                        p "id" "integer" "Failure id" true
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "id" args |> Option.bind tryInt64 with
                    | Some id when id > 0L ->
                        let! failure = learning.GetFailureAsync(id, ct)
                        match failure with
                        | Some record ->
                            let! workflow =
                                match record.ResolvedByWorkflowId with
                                | Some workflowId -> learning.GetWorkflowAsync(workflowId, ct)
                                | None -> Task.FromResult None
                            return ok (Formatting.formatFailureWithSolution record workflow)
                        | None -> return fail (sprintf "Failure not found: %d" id)
                    | _ -> return fail "failure_get requires a positive integer 'id'"
                }
            }
            {
                Schema = {
                    Name = "failure_link"
                    Description = "Link a recorded failed attempt to the workflow that eventually solved it, so future searches show the solution."
                    Parameters = [
                        p "failureId" "integer" "Id of the failed attempt" true
                        p "workflowId" "integer" "Id of the workflow that solved it" true
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "failureId" args |> Option.bind tryInt, Map.tryFind "workflowId" args |> Option.bind tryInt with
                    | Some failureId, Some workflowId when failureId > 0 && workflowId > 0 ->
                        let! linked = learning.LinkFailureToWorkflowAsync(failureId, workflowId, ct)
                        if linked then
                            return ok (sprintf "Linked failure #%d to workflow #%d" failureId workflowId)
                        else
                            return fail (sprintf "Failure #%d or workflow #%d was not found in the same project" failureId workflowId)
                    | _ -> return fail "failure_link requires positive integer 'failureId' and 'workflowId'"
                }
            }
            {
                Schema = {
                    Name = "failures_list"
                    Description = "List recently recorded failed attempts."
                    Parameters = [
                        p "projectId" "string" "Restrict to a project" false
                        p "limit" "integer" "Max results (default 10, max 100)" false
                    ]
                }
                Handler = fun args ct -> task {
                    let projectId = Map.tryFind "projectId" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
                    let! items = learning.ListFailuresAsync(projectId, limitOf "limit" 10 100 args, ct)
                    let! withSolutions = Formatting.resolveFailureWorkflowsAsync learning items ct
                    return ok (Formatting.formatFailuresWithSolutions withSolutions)
                }
            }
            {
                Schema = {
                    Name = "project_context"
                    Description = "Get a combined context bundle for a project: failed attempts to avoid, relevant memories and related workflows for a query. Use before starting work on a task."
                    Parameters = [
                        p "projectId" "string" "Project identifier" true
                        p "query" "string" "Task or question" true
                        p "limit" "integer" "Max items per section (default 5, max 20)" false
                    ]
                }
                Handler = fun args ct -> task {
                    match Map.tryFind "projectId" args, Map.tryFind "query" args with
                    | Some projectId, Some query when not (String.IsNullOrWhiteSpace projectId) && not (String.IsNullOrWhiteSpace query) ->
                        let limit = limitOf "limit" 5 20 args
                        let! hits = memory.SearchAsync({ Query = query; ProjectId = Some projectId; Kind = None; Limit = limit }, ct)
                        let! workflows = learning.SearchWorkflowsAsync(query, Some projectId, limit, ct)
                        let! failures = learning.SearchFailuresAsync(query, Some projectId, limit, ct)
                        let! withSolutions = Formatting.resolveFailureWorkflowsAsync learning failures ct
                        return ok (Formatting.formatContextWithSolutions hits workflows withSolutions)
                    | _ -> return fail "project_context requires 'projectId' and 'query'"
                }
            }
            {
                Schema = {
                    Name = "project_stats"
                    Description = "Summarize memories, failed attempts, repeated failures, linked solutions and workflows for a project or all projects."
                    Parameters = [
                        p "projectId" "string" "Project identifier (omit for all projects)" false
                        p "since" "string" "Only count records since a date like 2027-01-01 or a duration like 24h, 7d or 2w" false
                    ]
                }
                Handler = fun args ct -> task {
                    let projectId = Map.tryFind "projectId" args |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s))
                    let sinceResult =
                        match Map.tryFind "since" args with
                        | Some text when not (String.IsNullOrWhiteSpace text) ->
                            StatsWindow.parseSince DateTimeOffset.UtcNow text |> Result.map Some
                        | _ -> Ok None
                    match sinceResult with
                    | Error message -> return fail message
                    | Ok since ->
                        let! summary = stats.GetProjectStatsAsync(projectId, since, ct)
                        let scope =
                            match summary.ProjectId with
                            | Some id -> sprintf "project=%s" id
                            | None -> "project=all"
                        let window =
                            match summary.Since with
                            | Some date -> sprintf " since=%s" (date.ToString("yyyy-MM-dd"))
                            | None -> ""
                        return
                            ok (
                                sprintf "%s%s memories=%d notes=%d index_entries=%d failures=%d repeated_failures=%d repeat_rate=%.2f linked_failures=%d workflows=%d verified_workflows=%d"
                                    scope window summary.Memories summary.Notes summary.IndexEntries summary.Failures
                                    summary.RepeatedFailures summary.RepeatRate summary.LinkedFailures summary.Workflows summary.VerifiedWorkflows)
                }
            }
        ]

    /// The same tools limited to one project. They leave out the projectId parameter, refuse another project's id,
    /// and treat records of other projects as missing.
    let createForProject (projectId: string) (memory: IMemoryStore) (learning: ILearningStore) (stats: IStatsStore) : McpTool list =
        create (ProjectScope.memory projectId memory) (ProjectScope.learning projectId learning) (ProjectScope.stats projectId stats)
        |> List.map (fun tool ->
            { Schema = { tool.Schema with Parameters = tool.Schema.Parameters |> List.filter (fun p -> p.Name <> "projectId") }
              Handler = fun args ct ->
                match Map.tryFind "projectId" args with
                | Some other when not (String.IsNullOrWhiteSpace other) && other.Trim() <> projectId ->
                    Task.FromResult (fail (sprintf "This server only serves project '%s'. Leave projectId out." projectId))
                | _ -> tool.Handler (Map.add "projectId" projectId args) ct })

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

    /// Tools bound to the agent's memory and learning stores.
    let create (memory: IMemoryStore) (learning: ILearningStore) : ITool list =
        [
            StoreMemoryTool(memory) :> ITool
            SearchMemoryTool(memory) :> ITool
            SearchWorkflowsTool(learning) :> ITool
            SearchFailuresTool(learning) :> ITool
        ]

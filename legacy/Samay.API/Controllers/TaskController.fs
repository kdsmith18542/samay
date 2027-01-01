namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.AspNetCore.Authorization
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.Http
open Samay.Brain
open Samay.API.Models
open Samay.API.Hubs
open Samay.API.Services

/// <summary>
/// REST API controller for task engine operations
/// Provides task status, results, and event monitoring capabilities
/// </summary>
[<ApiController>]
[<Route("api/[controller]")>]
[<Authorize>]
type TaskController(
    logger: ILogger<TaskController>,
    taskEngine: TaskEngine,
    taskHub: TaskHub) =
    inherit ControllerBase()
    
    /// <summary>
    /// Get task status by ID
    /// </summary>
    /// <param name="id">The ID of the task</param>
    /// <returns>Current task status</returns>
    [<HttpGet("{id}/status")>]
    [<ProducesResponseType(typeof<TaskStatusResponse>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status404NotFound)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.GetTaskStatus(id: string) : Task<ActionResult<TaskStatusResponse>> =
        task {
            try
                logger.LogInformation("Getting status for task ID: {TaskId}", id)
                
                match taskEngine.GetTaskStatus(id) with
                | Some status ->
                    let response = {
                        TaskId = id
                        Status = status.ToString()
                        Timestamp = DateTimeOffset.UtcNow
                    }
                    return response
                | None ->
                    logger.LogWarning("Task not found with ID: {TaskId}", id)
                    return ActionResult<TaskStatusResponse>(this.NotFound({| message = $"Task with ID {id} not found" |}))
                    
            with ex ->
                logger.LogError(ex, "Error getting task status for ID: {TaskId}", id)
                return ActionResult<TaskStatusResponse>(this.StatusCode(500, {| message = "Internal server error occurred while getting task status" |}))
        }
    
    /// <summary>
    /// Get task result by ID
    /// </summary>
    /// <param name="id">The ID of the task</param>
    /// <returns>Task execution result</returns>
    [<HttpGet("{id}/result")>]
    [<ProducesResponseType(typeof<TaskResultResponse>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status404NotFound)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.GetTaskResult(id: string) : Task<ActionResult<TaskResultResponse>> =
        task {
            try
                logger.LogInformation("Getting result for task ID: {TaskId}", id)
                
                match taskEngine.GetTaskResult(id) with
                | Some result ->
                    let response = {
                        TaskId = id
                        IsSuccess = match result with | Ok _ -> true | Error _ -> false
                        Message = match result with | Ok _ -> "Task completed successfully" | Error msg -> msg
                        Timestamp = DateTimeOffset.UtcNow
                    }
                    return response
                | None ->
                    logger.LogWarning("Task result not found for ID: {TaskId}", id)
                    return ActionResult<TaskResultResponse>(this.NotFound({| message = $"Task result for ID {id} not found" |}))
                    
            with ex ->
                logger.LogError(ex, "Error getting task result for ID: {TaskId}", id)
                return ActionResult<TaskResultResponse>(this.StatusCode(500, {| message = "Internal server error occurred while getting task result" |}))
        }
    
    /// <summary>
    /// Cancel a running task
    /// </summary>
    /// <param name="id">The ID of the task to cancel</param>
    /// <returns>Success response</returns>
    [<HttpPost("{id}/cancel")>]
    [<ProducesResponseType(StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status404NotFound)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.CancelTask(id: string) : Task<IActionResult> =
        task {
            try
                logger.LogInformation("Cancelling task ID: {TaskId}", id)
                
                // Check if task exists first
                match taskEngine.GetTaskStatus(id) with
                | Some _ ->
                    taskEngine.CancelTask(id)
                    do! taskHub.NotifyTaskCancelled(id)
                    return this.Ok({| message = $"Task {id} cancelled successfully" |}) :> IActionResult
                | None ->
                    logger.LogWarning("Task not found for cancellation: {TaskId}", id)
                    return this.NotFound({| message = $"Task with ID {id} not found" |}) :> IActionResult
                    
            with ex ->
                logger.LogError(ex, "Error cancelling task ID: {TaskId}", id)
                return this.StatusCode(500, {| message = "Internal server error occurred while cancelling task" |}) :> IActionResult
        }
    
    /// <summary>
    /// Get recent task events
    /// </summary>
    /// <param name="limit">Maximum number of events to return (default: 50)</param>
    /// <returns>List of recent task events</returns>
    [<HttpGet("events")>]
    [<ProducesResponseType(typeof<TaskEventsResponse>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.GetTaskEvents([<FromQuery>] ?limit: int) : Task<ActionResult<TaskEventsResponse>> =
        task {
            try
                let limit = limit |> Option.defaultValue 50
                logger.LogInformation("Getting recent task events, limit: {Limit}", limit)
                
                let events = 
                    taskEngine.GetEvents()
                    |> Seq.take limit
                    |> Seq.map (fun event ->
                        match event with
                        | TaskStarted (taskId, timestamp) ->
                            {| Type = "Started"; TaskId = taskId; Timestamp = timestamp; Message = $"Task {taskId} started" |} :> obj
                        | TaskCompleted (taskId, timestamp, result) ->
                            let message = match result with | Ok _ -> $"Task {taskId} completed successfully" | Error msg -> $"Task {taskId} completed with error: {msg}"
                            {| Type = "Completed"; TaskId = taskId; Timestamp = timestamp; Message = message |} :> obj
                        | TaskFailed (taskId, timestamp, error) ->
                            {| Type = "Failed"; TaskId = taskId; Timestamp = timestamp; Message = $"Task {taskId} failed: {error}" |} :> obj
                        | TaskCancelled (taskId, timestamp) ->
                            {| Type = "Cancelled"; TaskId = taskId; Timestamp = timestamp; Message = $"Task {taskId} was cancelled" |} :> obj
                        | TaskDependencyAdded (taskId, dependencyId) ->
                            {| Type = "DependencyAdded"; TaskId = taskId; Timestamp = DateTimeOffset.UtcNow; Message = $"Task {taskId} depends on {dependencyId}" |} :> obj
                        | TaskPriorityChanged (taskId, oldPriority, newPriority) ->
                            {| Type = "PriorityChanged"; TaskId = taskId; Timestamp = DateTimeOffset.UtcNow; Message = $"Task {taskId} priority changed from {oldPriority} to {newPriority}" |} :> obj
                    )
                    |> Seq.toList
                
                let response = {
                    Events = events
                    TotalCount = events.Length
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                return response
                
            with ex ->
                logger.LogError(ex, "Error getting task events")
                return ActionResult<TaskEventsResponse>(this.StatusCode(500, {| message = "Internal server error occurred while getting task events" |}))
        }

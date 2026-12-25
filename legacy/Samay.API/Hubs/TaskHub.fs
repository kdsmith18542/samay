namespace Samay.API.Hubs

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Logging
open Samay.API.Models





/// <summary>
/// SignalR hub for real-time task updates and notifications
/// </summary>
type TaskHub(logger: ILogger<TaskHub>) =
    inherit Hub<ITaskClient>()
    
    /// Group name for task-specific subscriptions
    let getTaskGroup taskId = $"task-{taskId}"
    
    /// <summary>
    /// Called when a new client connects to the hub
    /// </summary>
    override this.OnConnectedAsync() =
        logger.LogInformation("Client connected: {ConnectionId}", this.Context.ConnectionId)
        base.OnConnectedAsync()
    
    /// <summary>
    /// Called when a client disconnects from the hub
    /// </summary>
    override this.OnDisconnectedAsync(ex: Exception) =
        logger.LogInformation("Client disconnected: {ConnectionId}", this.Context.ConnectionId)
        base.OnDisconnectedAsync(ex)
    
    /// <summary>
    /// Subscribe to updates for a specific task
    /// </summary>
    /// <param name="taskId">The ID of the task to subscribe to</param>
    [<HubMethodName("subscribeToTask")>]
    member this.SubscribeToTask(taskId: string) =
        System.Threading.Tasks.Task.Run(fun () ->
            logger.LogInformation("Client {ConnectionId} subscribed to task {TaskId}", 
                this.Context.ConnectionId, taskId)
                
            this.Groups.AddToGroupAsync(this.Context.ConnectionId, getTaskGroup taskId) |> ignore
            {| success = true; message = $"Subscribed to task {taskId}" |}
        )
    
    /// <summary>
    /// Unsubscribe from updates for a specific task
    /// </summary>
    /// <param name="taskId">The ID of the task to unsubscribe from</param>
    [<HubMethodName("unsubscribeFromTask")>]
    member this.UnsubscribeFromTask(taskId: string) =
        System.Threading.Tasks.Task.Run(fun () ->
            logger.LogInformation("Client {ConnectionId} unsubscribed from task {TaskId}", 
                this.Context.ConnectionId, taskId)
                
            this.Groups.RemoveFromGroupAsync(this.Context.ConnectionId, getTaskGroup taskId) |> ignore
            {| success = true; message = $"Unsubscribed from task {taskId}" |}
        )
    
    /// <summary>
    /// Subscribe to all task updates (used by monitoring clients like VS Code extension)
    /// </summary>
    [<HubMethodName("subscribeToAllTasks")>]
    member this.SubscribeToAllTasks() =
        System.Threading.Tasks.Task.Run(fun () ->
            logger.LogInformation("Client {ConnectionId} subscribed to all task updates", 
                this.Context.ConnectionId)
                
            // Add to a general monitoring group
            this.Groups.AddToGroupAsync(this.Context.ConnectionId, "all-tasks") |> ignore
            {| success = true; message = "Subscribed to all task updates" |}
        )
    
    /// <summary>
    /// Unsubscribe from all task updates
    /// </summary>
    [<HubMethodName("unsubscribeFromAllTasks")>]
    member this.UnsubscribeFromAllTasks() =
        System.Threading.Tasks.Task.Run(fun () ->
            logger.LogInformation("Client {ConnectionId} unsubscribed from all task updates", 
                this.Context.ConnectionId)
                
            this.Groups.RemoveFromGroupAsync(this.Context.ConnectionId, "all-tasks") |> ignore
            {| success = true; message = "Unsubscribed from all task updates" |}
        )
    
    /// <summary>
    /// Notify all clients about a new task
    /// </summary>
    /// <param name="task">The task that was created</param>
    member this.NotifyTaskCreated(task: Samay.API.Models.Task) =
        System.Threading.Tasks.Task.Run(fun () ->
            let group = getTaskGroup task.Id
            logger.LogDebug("Notifying group {Group} about new task: {TaskId}", group, task.Id)
            
            // Notify the specific task group
            this.Clients.Group(group).TaskCreated(task) |> ignore
            
            // Notify all monitoring clients (like VS Code extension)
            this.Clients.Group("all-tasks").TaskCreated(task) |> ignore
            
            // Also notify the general updates channel
            let taskEvent: Samay.API.Models.TaskEvent = {
                EventType = Samay.API.Models.TaskEventType.Created
                Task = task
                Timestamp = DateTimeOffset.UtcNow
                UserId = None
                Metadata = None
            }
            this.Clients.All.TaskEvent(taskEvent) |> ignore
        )
    
    /// <summary>
    /// Notify all clients about a task update
    /// </summary>
    /// <param name="task">The updated task</param>
    member this.NotifyTaskUpdated(task: Samay.API.Models.Task) =
        System.Threading.Tasks.Task.Run(fun () ->
            let group = getTaskGroup task.Id
            logger.LogDebug("Notifying group {Group} about task update: {TaskId}", group, task.Id)
            
            // Notify the specific task group
            this.Clients.Group(group).TaskUpdated(task) |> ignore
            
            // Notify all monitoring clients (like VS Code extension)
            this.Clients.Group("all-tasks").TaskUpdated(task) |> ignore
            
            // Also notify the general updates channel
            let taskEvent: Samay.API.Models.TaskEvent = {
                EventType = Samay.API.Models.TaskEventType.Updated
                Task = task
                Timestamp = DateTimeOffset.UtcNow
                UserId = None
                Metadata = None
            }
            this.Clients.All.TaskEvent(taskEvent) |> ignore
        )
    
    /// <summary>
    /// Notify all clients about a task status change
    /// </summary>
    /// <param name="taskId">The ID of the task</param>
    /// <param name="status">The new status</param>
    member this.NotifyTaskStatusChanged(taskId: string, status: string) =
        System.Threading.Tasks.Task.Run(fun () ->
            let group = getTaskGroup taskId
            logger.LogDebug("Notifying group {Group} about status change for task {TaskId}: {Status}", 
                group, taskId, status)
            
            // Notify the specific task group
            this.Clients.Group(group).TaskStatusChanged(taskId, status) |> ignore
            
            // Notify all monitoring clients (like VS Code extension)
            this.Clients.Group("all-tasks").TaskStatusChanged(taskId, status) |> ignore
            
            // Also notify the general updates channel
            // Note: We need to get the task first to create a proper TaskEvent
            // For now, we'll just send the status change notification
        )
    
    /// <summary>
    /// Notify all clients about a task being deleted
    /// </summary>
    /// <param name="taskId">The ID of the deleted task</param>
    member this.NotifyTaskDeleted(taskId: string) =
        System.Threading.Tasks.Task.Run(fun () ->
            let group = getTaskGroup taskId
            logger.LogDebug("Notifying group {Group} about task deletion: {TaskId}", group, taskId)
            
            // Notify the specific task group
            this.Clients.Group(group).TaskDeleted(taskId) |> ignore
            
            // Also notify the general updates channel
            // Note: We can't create a proper TaskEvent without the task object
            // For now, we'll just send the deletion notification
        )
    
    /// <summary>
    /// Notify all clients about a task being cancelled
    /// </summary>
    /// <param name="taskId">The ID of the cancelled task</param>
    member this.NotifyTaskCancelled(taskId: string) =
        System.Threading.Tasks.Task.Run(fun () ->
            let group = getTaskGroup taskId
            logger.LogDebug("Notifying group {Group} about task cancellation: {TaskId}", group, taskId)
            
            // Notify the specific task group
            this.Clients.Group(group).TaskCancelled(taskId) |> ignore
            
            // Also notify the general updates channel
            // Note: We can't create a proper TaskEvent without the task object
            // For now, we'll just send the cancellation notification
        )
    
    /// <summary>
    /// Notify all clients about a task's progress update
    /// </summary>
    /// <param name="taskId">The ID of the task</param>
    /// <param name="progress">The new progress percentage</param>
    member this.NotifyTaskProgressUpdated(taskId: string, progress: int) =
        System.Threading.Tasks.Task.Run(fun () ->
            let group = getTaskGroup taskId
            logger.LogDebug("Notifying group {Group} about task progress update for task {TaskId}: {Progress}", 
                group, taskId, progress)
            
            // Notify the specific task group
            this.Clients.Group(group).TaskProgressUpdated(taskId, progress) |> ignore
            
            // Also notify the general updates channel
            // Note: We need to get the task first to create a proper TaskEvent
            // For now, we'll just send the progress update notification
        )
    
    /// <summary>
    /// Notify all clients about a general task event
    /// </summary>
    /// <param name="taskEvent">The task event</param>
    member this.NotifyTaskEvent(taskEvent: Samay.API.Models.TaskEvent) =
        System.Threading.Tasks.Task.Run(fun () ->
            logger.LogDebug("Notifying all clients about task event for task {TaskId}: {EventType}", 
                taskEvent.Task.Id, taskEvent.EventType)
            this.Clients.All.TaskEvent(taskEvent) |> ignore
        )

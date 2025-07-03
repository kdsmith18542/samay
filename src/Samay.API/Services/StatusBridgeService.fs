namespace Samay.API.Services

open System
open System.Text.Json
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Hosting
open Samay.API.Hubs
open Samay.Brain
open FSharp.SystemTextJson

/// <summary>
/// Service that bridges status updates from agent stderr to SignalR clients
/// </summary>
type StatusBridgeService(logger: ILogger<StatusBridgeService>, hubContext: IHubContext<TaskHub, ITaskClient>) =
    inherit BackgroundService()
    
    // In-memory store for running tasks (for reconnection synchronization)
    let runningTasks = System.Collections.Concurrent.ConcurrentDictionary<string, string>()
    
    /// <summary>
    /// Process a status update from agent stderr and broadcast to clients
    /// </summary>
    member this.ProcessStatusUpdate(statusJson: string) =
        try
            logger.LogDebug("Processing status update: {StatusJson}", statusJson)
            
            // Parse the status update
            let options = JsonSerializerOptions(PropertyNameCaseInsensitive = true)
            options.Converters.Add(JsonFSharpConverter())
            let statusEvent = JsonSerializer.Deserialize<StatusUpdateEvent>(statusJson, options)
            
            if statusEvent.EventType = "StatusUpdate" && not (isNull (box statusEvent.Payload)) then
                let payload = statusEvent.Payload
                
                // Update running tasks store
                if payload.Status = "running" then
                    runningTasks.[payload.TaskId] <- statusJson
                elif payload.Status = "completed" || payload.Status = "error" then
                    runningTasks.TryRemove(payload.TaskId) |> ignore
                
                // Broadcast to all monitoring clients (like VS Code extension)
                let statusChangeTask = hubContext.Clients.Group("all-tasks").TaskStatusChanged(payload.TaskId, payload.Status)
                statusChangeTask.Wait()
                
                // Also broadcast the full status update as a custom event
                let statusUpdateTask = hubContext.Clients.Group("all-tasks").SendAsync("StatusUpdate", statusEvent)
                statusUpdateTask.Wait()
                
                logger.LogInformation("Broadcasted status update for task {TaskId}: {Status} - {Phase}", 
                    payload.TaskId, payload.Status, payload.Phase)
            else
                logger.LogWarning("Invalid status update format: {StatusJson}", statusJson)
                
        with ex ->
            logger.LogError(ex, "Error processing status update: {StatusJson}", statusJson)
    
    /// <summary>
    /// Send all running task statuses to a newly connected client
    /// </summary>
    member this.SynchronizeNewConnection(connectionId: string) =
        try
            logger.LogDebug("Synchronizing running tasks for new connection: {ConnectionId}", connectionId)
            
            for kvp in runningTasks do
                let statusJson = kvp.Value
                let options = JsonSerializerOptions(PropertyNameCaseInsensitive = true)
                options.Converters.Add(JsonFSharpConverter())
                let statusEvent = JsonSerializer.Deserialize<StatusUpdateEvent>(statusJson, options)
                
                // Send status to the specific connection
                let syncTask = hubContext.Clients.Client(connectionId).SendAsync("StatusUpdate", statusEvent)
                syncTask.Wait()
                
            logger.LogInformation("Synchronized {Count} running tasks for connection {ConnectionId}", 
                runningTasks.Count, connectionId)
                
        with ex ->
            logger.LogError(ex, "Error synchronizing connection {ConnectionId}", connectionId)
    
    /// <summary>
    /// Background service execution (placeholder for now)
    /// </summary>
    override this.ExecuteAsync(stoppingToken: System.Threading.CancellationToken) =
        System.Threading.Tasks.Task.Run(fun () ->
            logger.LogInformation("StatusBridgeService started")
            
            // Keep the service running
            while not stoppingToken.IsCancellationRequested do
                System.Threading.Tasks.Task.Delay(5000, stoppingToken).Wait()
                
            logger.LogInformation("StatusBridgeService stopped")
        )

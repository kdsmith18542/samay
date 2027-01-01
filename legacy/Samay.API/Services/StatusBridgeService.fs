namespace Samay.API.Services

open System
open System.IO
open System.IO.Pipes
open System.Text.Json
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Hosting
open Samay.API.Hubs
open Samay.Brain
open Samay.Brain.Reporting

/// <summary>
/// Service that bridges status updates from agent via IPC to SignalR clients
/// </summary>
type StatusBridgeService(logger: ILogger<StatusBridgeService>, hubContext: IHubContext<TaskHub, ITaskClient>) =
    inherit BackgroundService()
    
    // In-memory store for running tasks (for reconnection synchronization)
    let runningTasks = System.Collections.Concurrent.ConcurrentDictionary<string, string>()
    
    // Named pipe for IPC communication with agent
    let pipeName = "SamayAgentStatus"
    
    /// <summary>
    /// Process a status update from agent IPC and broadcast to clients
    /// </summary>
    member this.ProcessStatusUpdate(statusJson: string) =
        try
            logger.LogDebug("Processing status update: {StatusJson}", statusJson)
            
            // Parse the status update
            let options = JsonSerializerOptions(PropertyNameCaseInsensitive = true)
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
                let statusEvent = JsonSerializer.Deserialize<StatusUpdateEvent>(statusJson, options)
                
                // Send status to the specific connection
                let syncTask = hubContext.Clients.Client(connectionId).SendAsync("StatusUpdate", statusEvent)
                syncTask.Wait()
                
            logger.LogInformation("Synchronized {Count} running tasks for connection {ConnectionId}", 
                runningTasks.Count, connectionId)
                
        with ex ->
            logger.LogError(ex, "Error synchronizing connection {ConnectionId}", connectionId)
    
    /// <summary>
    /// Handle IPC communication with agent using Named Pipes
    /// </summary>
    member private this.HandleIpcCommunication(stoppingToken: System.Threading.CancellationToken) =
        async {
            logger.LogInformation("Starting IPC communication on pipe: {PipeName}", pipeName)
            
            while not stoppingToken.IsCancellationRequested do
                try
                    // Create named pipe server
                    use pipeServer = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous)
                    
                    logger.LogDebug("Waiting for agent connection on pipe: {PipeName}", pipeName)
                    
                    // Wait for agent to connect
                    let! _ = pipeServer.WaitForConnectionAsync() |> Async.AwaitTask
                    
                    logger.LogInformation("Agent connected to IPC pipe: {PipeName}", pipeName)
                    
                    // Handle communication while connected
                    let! _ = this.HandlePipeCommunication(pipeServer, stoppingToken)
                    
                    // Disconnect and wait for next connection
                    pipeServer.Disconnect()
                    logger.LogDebug("Agent disconnected from IPC pipe: {PipeName}", pipeName)
                    
                with
                | :? OperationCanceledException ->
                    logger.LogInformation("IPC communication cancelled")
                    return ()
                | ex ->
                    logger.LogError(ex, "Error in IPC communication, retrying in 5 seconds")
                    do! Async.Sleep(5000)
        }
    
    /// <summary>
    /// Handle communication over a connected named pipe
    /// </summary>
    member private this.HandlePipeCommunication(pipeServer: NamedPipeServerStream, stoppingToken: System.Threading.CancellationToken) =
        async {
            use reader = new StreamReader(pipeServer)
            
            while not stoppingToken.IsCancellationRequested && pipeServer.IsConnected do
                try
                    // Read a line from the pipe (JSON status update)
                    let! line = reader.ReadLineAsync() |> Async.AwaitTask
                    
                    if not (String.IsNullOrWhiteSpace(line)) then
                        // Process the status update
                        this.ProcessStatusUpdate(line)
                    else
                        // Empty line might indicate end of communication
                        do! Async.Sleep(100)
                        
                with
                | :? EndOfStreamException ->
                    logger.LogDebug("End of stream reached on IPC pipe")
                    return ()
                | :? IOException as ex ->
                    logger.LogDebug("IO error on IPC pipe: {Error}", ex.Message)
                    return ()
                | ex ->
                    logger.LogError(ex, "Error reading from IPC pipe")
                    return ()
        }
    
    /// <summary>
    /// Background service execution: use Named Pipes for real IPC communication with agent
    /// </summary>
    override this.ExecuteAsync(stoppingToken: System.Threading.CancellationToken) =
        Task.Run(fun () ->
            logger.LogInformation("StatusBridgeService started with IPC communication")
            
            // Start IPC communication
            let ipcTask = this.HandleIpcCommunication(stoppingToken) |> Async.StartAsTask
            
            // Wait for cancellation
            while not stoppingToken.IsCancellationRequested do
                Task.Delay(1000, stoppingToken).Wait()
            
            logger.LogInformation("StatusBridgeService stopped")
        )

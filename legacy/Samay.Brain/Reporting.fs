namespace Samay.Brain

open System
open System.IO
open System.IO.Pipes
open System.Text.Json
open System.Threading.Tasks

/// Status update payload for real-time agent status monitor
[<CLIMutable>]
type StatusPayload = {
    TaskId: string
    Status: string
    Phase: string
    Message: string
    Progress: float option
    Metadata: obj option
}

/// Status update event wrapper
[<CLIMutable>]
type StatusUpdateEvent = {
    EventType: string
    Timestamp: DateTimeOffset
    Payload: StatusPayload
}

/// Reporting module for task status updates and IPC communication
module Reporting =

    /// IPC client for sending status updates to the API service
    type IpcStatusClient() =
        let pipeName = "SamayAgentStatus"
        
        /// Send a status update via Named Pipes IPC
        member this.SendStatusUpdate(statusEvent: StatusUpdateEvent) : Async<Result<unit, string>> =
            async {
                try
                    use pipeClient = new NamedPipeClientStream(".", pipeName, PipeDirection.Out)
                    
                    // Connect to the server
                    do! pipeClient.ConnectAsync(5000) |> Async.AwaitTask
                    
                    // Serialize the status event to JSON
                    let options = JsonSerializerOptions(WriteIndented = false)
                    let json = JsonSerializer.Serialize(statusEvent, options)
                    
                    // Send the JSON line
                    use writer = new StreamWriter(pipeClient)
                    do! writer.WriteLineAsync(json) |> Async.AwaitTask
                    do! writer.FlushAsync() |> Async.AwaitTask
                    
                    return Ok()
                    
                with
                | :? TimeoutException ->
                    return Error "Timeout connecting to IPC server"
                | :? IOException as ex ->
                    return Error $"IO error sending status update: {ex.Message}"
                | ex ->
                    return Error $"Error sending status update: {ex.Message}"
            }
        
        /// Send a simple status update with task ID and status
        member this.ReportStatus(taskId: string, status: string, phase: string, message: string) : Async<Result<unit, string>> =
            let statusEvent = {
                EventType = "StatusUpdate"
                Timestamp = DateTimeOffset.UtcNow
                Payload = {
                    TaskId = taskId
                    Status = status
                    Phase = phase
                    Message = message
                    Progress = None
                    Metadata = None
                }
            }
            this.SendStatusUpdate(statusEvent)
        
        /// Send a status update with progress information
        member this.ReportProgress(taskId: string, status: string, phase: string, progress: float, message: string) : Async<Result<unit, string>> =
            let statusEvent = {
                EventType = "StatusUpdate"
                Timestamp = DateTimeOffset.UtcNow
                Payload = {
                    TaskId = taskId
                    Status = status
                    Phase = phase
                    Message = message
                    Progress = Some progress
                    Metadata = None
                }
            }
            this.SendStatusUpdate(statusEvent)

    /// Global IPC client instance
    let private ipcClient = IpcStatusClient()
    
    /// Report task status via IPC (preferred method)
    let reportStatusViaIpc (taskId: string) (status: string) (phase: string) (message: string) : Async<Result<unit, string>> =
        ipcClient.ReportStatus(taskId, status, phase, message)
    
    /// Report task progress via IPC
    let reportProgressViaIpc (taskId: string) (status: string) (phase: string) (progress: float) (message: string) : Async<Result<unit, string>> =
        ipcClient.ReportProgress(taskId, status, phase, progress, message)
    
    /// Report task status (legacy method - writes to log file as fallback)
    let reportStatus (taskId: string) (status: string) (phase: string) (message: string) : unit =
        try
            // Try IPC first
            let ipcResult = reportStatusViaIpc taskId status phase message |> Async.RunSynchronously
            match ipcResult with
            | Ok _ -> 
                printfn $"[IPC] Status update sent for task {taskId}: {status} - {phase}"
            | Error error ->
                // Fallback to log file if IPC fails
                printfn $"[WARN] IPC failed ({error}), falling back to log file"
                let statusEvent = {
                    EventType = "StatusUpdate"
                    Timestamp = DateTimeOffset.UtcNow
                    Payload = {
                        TaskId = taskId
                        Status = status
                        Phase = phase
                        Message = message
                        Progress = None
                        Metadata = None
                    }
                }
                let options = JsonSerializerOptions(WriteIndented = false)
                let json = JsonSerializer.Serialize(statusEvent, options)
                File.AppendAllText("agent_status.log", json + Environment.NewLine)
                printfn $"[LOG] Status update written to log file for task {taskId}: {status} - {phase}"
        with
        | ex ->
            printfn $"[ERROR] Failed to report status for task {taskId}: {ex.Message}"
    
    /// Report task progress (legacy method - writes to log file as fallback)
    let reportProgress (taskId: string) (status: string) (phase: string) (progress: float) (message: string) : unit =
        try
            // Try IPC first
            let ipcResult = reportProgressViaIpc taskId status phase progress message |> Async.RunSynchronously
            match ipcResult with
            | Ok _ -> 
                printfn $"[IPC] Progress update sent for task {taskId}: {status} - {phase} ({progress:P0})"
            | Error error ->
                // Fallback to log file if IPC fails
                printfn $"[WARN] IPC failed ({error}), falling back to log file"
                let statusEvent = {
                    EventType = "StatusUpdate"
                    Timestamp = DateTimeOffset.UtcNow
                    Payload = {
                        TaskId = taskId
                        Status = status
                        Phase = phase
                        Message = message
                        Progress = Some progress
                        Metadata = None
                    }
                }
                let options = JsonSerializerOptions(WriteIndented = false)
                let json = JsonSerializer.Serialize(statusEvent, options)
                File.AppendAllText("agent_status.log", json + Environment.NewLine)
                printfn $"[LOG] Progress update written to log file for task {taskId}: {status} - {phase} ({progress:P0})"
        with
        | ex ->
            printfn $"[ERROR] Failed to report progress for task {taskId}: {ex.Message}"

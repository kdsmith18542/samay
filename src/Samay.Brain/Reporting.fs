module Reporting

open System
open System.Text.Json
open System.Text.Json.Serialization

/// Status update payload for real-time agent status monitor
[<CLIMutable>]
type StatusPayload = {
    TaskId: string
    Status: string
    Phase: string
    Message: string
    Timestamp: DateTimeOffset
}

/// Status update event wrapper
[<CLIMutable>]
type StatusUpdateEvent = {
    EventType: string
    Payload: StatusPayload
}

/// Emit a status update as JSON to stderr for bridge/web server to relay
let reportStatus (taskId: string) (status: string) (phase: string) (message: string) =
    let payload = {
        TaskId = taskId
        Status = status
        Phase = phase
        Message = message
        Timestamp = DateTimeOffset.UtcNow
    }
    let event = {
        EventType = "StatusUpdate"
        Payload = payload
    }
    let options = JsonSerializerOptions(WriteIndented = false)
    options.Converters.Add(JsonFSharpConverter())
    let json = JsonSerializer.Serialize(event, options)
    System.Console.Error.WriteLine(json)

namespace Samay.API.Models

open System
open System.Text.Json.Serialization

/// Request model for chat endpoint
[<CLIMutable>]
type ChatRequest = {
    /// The message from the user
    [<JsonPropertyName("message")>]
    Message: string
}

/// Response model for chat endpoint
[<CLIMutable>]
type ChatResponse = {
    /// The response message
    [<JsonPropertyName("message")>]
    Message: string
    
    /// Timestamp of the response
    [<JsonPropertyName("timestamp")>]
    Timestamp: DateTimeOffset
    
    /// Success status
    [<JsonPropertyName("success")>]
    Success: bool
    
    /// Error message if any
    [<JsonPropertyName("error")>]
    Error: string option
}

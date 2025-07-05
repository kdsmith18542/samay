namespace Samay.API.Models

open System
open System.Text.Json.Serialization

/// Request model for generate endpoint
[<CLIMutable>]
type GenerateRequest = {
    /// The prompt for code generation
    [<JsonPropertyName("prompt")>]
    Prompt: string
}

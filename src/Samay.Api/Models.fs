namespace Samay.Api

open System.Text.Json.Serialization

/// Request bodies for the Samay local API.
[<CLIMutable>]
type AskBody = {
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("prompt")>] Prompt: string
    [<JsonPropertyName("workingDirectory")>] WorkingDirectory: string option
    [<JsonPropertyName("maxSteps")>] MaxSteps: int option
    [<JsonPropertyName("useMemory")>] UseMemory: bool option
}

[<CLIMutable>]
type MemoryStoreBody = {
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("kind")>] Kind: string option
    [<JsonPropertyName("title")>] Title: string
    [<JsonPropertyName("content")>] Content: string
    [<JsonPropertyName("tags")>] Tags: string list option
    [<JsonPropertyName("importance")>] Importance: float option
}

[<CLIMutable>]
type MemorySearchBody = {
    [<JsonPropertyName("query")>] Query: string
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("kind")>] Kind: string option
    [<JsonPropertyName("limit")>] Limit: int option
}

[<CLIMutable>]
type WorkflowBody = {
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("title")>] Title: string
    [<JsonPropertyName("description")>] Description: string
    [<JsonPropertyName("plan")>] Plan: string
    [<JsonPropertyName("result")>] Result: string
    [<JsonPropertyName("tags")>] Tags: string list option
    [<JsonPropertyName("verified")>] Verified: bool option
}

[<CLIMutable>]
type WorkflowSearchBody = {
    [<JsonPropertyName("query")>] Query: string
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("limit")>] Limit: int option
}

[<CLIMutable>]
type FailureBody = {
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("title")>] Title: string
    [<JsonPropertyName("description")>] Description: string
    [<JsonPropertyName("error")>] Error: string
    [<JsonPropertyName("attempt")>] Attempt: string
}

[<CLIMutable>]
type ContextBody = {
    [<JsonPropertyName("projectId")>] ProjectId: string
    [<JsonPropertyName("query")>] Query: string
    [<JsonPropertyName("limit")>] Limit: int option
}

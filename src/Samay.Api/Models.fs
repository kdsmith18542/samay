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

[<CLIMutable>]
type CodeTaskBody = {
    [<JsonPropertyName("code")>] Code: string option
    [<JsonPropertyName("prompt")>] Prompt: string option
    [<JsonPropertyName("language")>] Language: string option
    [<JsonPropertyName("filePath")>] FilePath: string option
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("workingDirectory")>] WorkingDirectory: string option
    [<JsonPropertyName("maxSteps")>] MaxSteps: int option
}

[<CLIMutable>]
type CodeScanBody = {
    [<JsonPropertyName("filePath")>] FilePath: string
    [<JsonPropertyName("workingDirectory")>] WorkingDirectory: string option
}

[<CLIMutable>]
type CodeIndexBody = {
    [<JsonPropertyName("projectPath")>] ProjectPath: string option
    [<JsonPropertyName("projectId")>] ProjectId: string option
    [<JsonPropertyName("maxFiles")>] MaxFiles: int option
}

[<CLIMutable>]
type CodeTaskResponse = {
    [<JsonPropertyName("result")>] Result: string
    [<JsonPropertyName("raw")>] Raw: string
    [<JsonPropertyName("succeeded")>] Succeeded: bool
    [<JsonPropertyName("model")>] Model: string
    [<JsonPropertyName("error")>] Error: string option
}

[<CLIMutable>]
type ScanIssueDto = {
    [<JsonPropertyName("type")>] IssueType: string
    [<JsonPropertyName("line")>] Line: int
    [<JsonPropertyName("column")>] Column: int
    [<JsonPropertyName("message")>] Message: string
    [<JsonPropertyName("suggestion")>] Suggestion: string
    [<JsonPropertyName("severity")>] Severity: string
}

[<CLIMutable>]
type StatsResponse = {
    [<JsonPropertyName("memories")>] Memories: int
    [<JsonPropertyName("workflows")>] Workflows: int
    [<JsonPropertyName("failures")>] Failures: int
    [<JsonPropertyName("projectIndexed")>] ProjectIndexed: int
    [<JsonPropertyName("projectChunks")>] ProjectChunks: int
}

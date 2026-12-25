namespace Samay.API.Models

open System
open System.Text.Json.Serialization

/// Request model for chat endpoint
[<CLIMutable>]
type ChatRequest = {
    /// The message from the user
    [<JsonPropertyName("message")>]
    Message: string
    
    /// The project ID for context
    [<JsonPropertyName("projectId")>]
    ProjectId: string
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

/// Request model for work-on endpoint
[<CLIMutable>]
type WorkOnRequest = {
    /// The ID of the issue to work on
    [<JsonPropertyName("issueId")>]
    IssueId: string
    
    /// The project path for context
    [<JsonPropertyName("projectPath")>]
    ProjectPath: string
}

/// Request model for index-project endpoint
[<CLIMutable>]
type IndexProjectRequest = {
    /// The directory path to index
    [<JsonPropertyName("directoryPath")>]
    DirectoryPath: string
}

/// Request model for refactor endpoint
[<CLIMutable>]
type RefactorRequest = {
    /// The file path to refactor
    [<JsonPropertyName("filePath")>]
    FilePath: string
}

/// Request model for review endpoint
[<CLIMutable>]
type ReviewRequest = {
    /// The file path to review
    [<JsonPropertyName("filePath")>]
    FilePath: string
}

/// Request model for generate endpoint
[<CLIMutable>]
type GenerateRequest = {
    /// The prompt for code generation
    [<JsonPropertyName("prompt")>]
    Prompt: string
}

/// Request model for explain endpoint
[<CLIMutable>]
type ExplainRequest = {
    /// The file path to explain
    [<JsonPropertyName("filePath")>]
    FilePath: string
}

/// Request model for feedback endpoint
[<CLIMutable>]
type FeedbackRequest = {
    /// The interaction ID to provide feedback for
    [<JsonPropertyName("interactionId")>]
    InteractionId: string
    
    /// The rating (1-5)
    [<JsonPropertyName("rating")>]
    Rating: int
}

/// Request model for code quality analysis endpoint
[<CLIMutable>]
type CodeQualityRequest = {
    /// The project path to analyze
    [<JsonPropertyName("projectPath")>]
    ProjectPath: string
}

/// Request model for execute-plan endpoint
[<CLIMutable>]
type ExecutePlanRequest = {
    /// The issue ID to execute the plan for
    [<JsonPropertyName("issueId")>]
    IssueId: string
    
    /// The project path for context
    [<JsonPropertyName("projectPath")>]
    ProjectPath: string
    
    /// The plan to execute
    [<JsonPropertyName("plan")>]
    Plan: string
}

/// Simple message response
[<CLIMutable>]
type MessageResponse = {
    /// The message content
    [<JsonPropertyName("message")>]
    Message: string
    
    /// Message level (info, warning, error)
    [<JsonPropertyName("level")>]
    Level: string
}

/// Chat interaction record
[<CLIMutable>]
type ChatInteraction = {
    /// The message content
    [<JsonPropertyName("content")>]
    Content: string
    
    /// The role (user/assistant)
    [<JsonPropertyName("role")>]
    Role: string
    
    /// The timestamp
    [<JsonPropertyName("timestamp")>]
    Timestamp: string
}

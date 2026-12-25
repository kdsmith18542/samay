module Samay.Brain.Shared

open System.Text.Json.Serialization
open Samay.Brain.Config
open Samay.Brain.Types
open Samay.Brain.LLMProvider
open Samay.Brain.VectorIndex

// Defines the structured JSON output that the CLI/Agent sends to the UI.

[<CLIMutable>]
type DisplayMessagePayload = {
    Message: string
    Level: string // "info", "error", "warning"
}

[<CLIMutable>]
type DisplayDiffPayload = {
    FilePath: string
    OriginalCode: string
    SuggestedCode: string
}

[<CLIMutable>]
type RenderIssueListPayload = {
    Issues: TrackedIssue list // List of tracked issues to render
}

type ActionType =
    | DisplayMessage
    | DisplayDiff
    | RenderIssueList

[<CLIMutable>]
type Action = {
    ActionType: ActionType
    Payload: obj
}

[<CLIMutable>]
type JsonResult = {
    Actions: Action list
}

/// Working memory type for tracking agent's work on issues
type WorkingMemoryRecord = {
    Plan: string
    InitialCode: string
    Tests: string
}

/// Verification result type
type VerificationResult = 
    | Success
    | Failure of string

/// Command context type for CLI operations
type CommandContext = {
    Config: AppConfig
    Logger: ILogger
    ProjectId: string
    LLMProvider: LLMProvider.ILLMProvider
    VectorIndexManager: VectorIndex.VectorIndexManager
    UserId: string
    SessionId: string
}

/// Helper function to create LLM config from AppConfig
let getLLMConfig (config: AppConfig) : LLMProvider.LLMConfig =
    {
        ProviderType = LLMProvider.LLMProviderType.LMStudio
        ModelName = "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0"
        ApiKey = Some "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"  // Use model name without quantization as API key
        BaseUrl = Some config.LocalLlmUrl
        Temperature = 0.1  // Lower temperature for more focused responses
        MaxTokens = Some 3000  // Use 3000 tokens for max server context window
    }

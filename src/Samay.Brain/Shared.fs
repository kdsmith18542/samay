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
    // This would contain a list of TrackedIssue, assuming that type is defined elsewhere.
    // For now, we'll use a placeholder.
    Issues: obj list
}

[<JsonConverter(typeof<JsonStringEnumConverter>)>]
type ActionType =
    | DisplayMessage
    | DisplayDiff
    | RenderIssueList

type Action =
    | DisplayMessage of DisplayMessagePayload
    | DisplayDiff of DisplayDiffPayload
    | RenderIssueList of RenderIssueListPayload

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
        ModelName = "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
        ApiKey = config.LocalLlmApiKey
        BaseUrl = Some config.LocalLlmUrl
        Temperature = 0.2
        MaxTokens = Some 2048
    }

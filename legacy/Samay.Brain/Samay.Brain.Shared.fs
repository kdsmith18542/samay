namespace Samay.Brain

open System
open Samay.Brain.Config // For AppConfig
open Samay.Brain.Types // For ILogger
open Samay.Brain.LLMProvider // For ILLMProvider
open Samay.Brain.VectorIndex // For VectorIndexManager

/// Display message type for CLI output
type DisplayMessage = {
    Message: string
    Level: string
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
    LLMProvider: ILLMProvider
    VectorIndexManager: VectorIndex.VectorIndexManager
    UserId: string
    SessionId: string
}
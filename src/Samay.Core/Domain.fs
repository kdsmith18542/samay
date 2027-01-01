namespace Samay.Core

open System

/// A single chat message exchanged with an LLM.
[<CLIMutable>]
type ChatMessage = {
    Role: string      // "system" | "user" | "assistant"
    Content: string
}

/// Describes one parameter accepted by a tool.
[<CLIMutable>]
type ToolParameter = {
    Name: string
    Type: string      // "string" | "integer" | "number" | "boolean"
    Description: string
    Required: bool
}

/// Declarative description of a tool, surfaced to LLMs and MCP clients.
[<CLIMutable>]
type ToolSchema = {
    Name: string
    Description: string
    Parameters: ToolParameter list
}

/// A parsed tool invocation requested by a model.
type ToolCall = {
    Name: string
    Arguments: Map<string, string>
}

/// Outcome of executing a tool.
type ToolResult = {
    Output: string
    IsError: bool
}

/// Kinds used by the folder indexer.
module MemoryKinds =
    [<Literal>]
    let ProjectIndex = "project-index"
    [<Literal>]
    let CodeChunk = "code-chunk"
    [<Literal>]
    let DocChunk = "doc-chunk"
    let indexKinds = [ ProjectIndex; CodeChunk; DocChunk ]

/// A durable unit of project knowledge stored in the Samay Brain.
[<CLIMutable>]
type MemoryRecord = {
    Id: string
    ProjectId: string
    Kind: string
    Title: string
    Content: string
    Tags: string list
    Importance: float
    CreatedAt: DateTimeOffset
}

[<CLIMutable>]
type MemoryQuery = {
    Query: string
    ProjectId: string option
    Kind: string option
    Limit: int
}

[<CLIMutable>]
type MemoryHit = {
    Record: MemoryRecord
    Score: float
    MatchedBy: string
}

/// A workflow captured for reuse on similar tasks.
/// Stores only keep Verified=true when Evidence says what proved it (test run, commit, command output).
[<CLIMutable>]
type WorkflowRecord = {
    Id: int64
    ProjectId: string
    Title: string
    Description: string
    Plan: string
    Result: string
    Tags: string list
    Verified: bool
    Evidence: string
    CreatedAt: DateTimeOffset
}

/// A failed attempt captured so future runs can avoid repeating it.
[<CLIMutable>]
type FailureRecord = {
    Id: int64
    ProjectId: string
    Title: string
    Description: string
    Error: string
    Attempt: string
    CreatedAt: DateTimeOffset
    /// The workflow that solved this failure, once one has been recorded.
    ResolvedByWorkflowId: int64 option
}

/// Summary of everything Samay has stored for a project (or for all projects).
[<CLIMutable>]
type ProjectStats = {
    ProjectId: string option
    Since: DateTimeOffset option
    Memories: int
    Notes: int
    IndexEntries: int
    Failures: int
    RepeatedFailures: int
    RepeatRate: float
    LinkedFailures: int
    Workflows: int
    VerifiedWorkflows: int
}

/// Audit trail entry.
[<CLIMutable>]
type AuditEvent = {
    Timestamp: DateTimeOffset
    Actor: string
    Action: string
    Resource: string
    Outcome: string
    Detail: string
}

/// Event emitted while the agent loop runs.
type AgentStep =
    | Thought of text: string
    | ToolInvoked of name: string * arguments: Map<string, string>
    | ToolCompleted of name: string * output: string * isError: bool
    | Final of answer: string
    | Failed of error: string

type AgentRequest = {
    ProjectId: string
    Prompt: string
    MaxSteps: int
    UseMemory: bool
    WorkingDirectory: string option
    AllowWrite: bool
    AllowShell: bool
}

type AgentRunResult = {
    Answer: string
    Steps: AgentStep list
    Succeeded: bool
    Error: string option
    Model: string
    Duration: TimeSpan
}

/// The fixed wording of failures recorded by the capture hook.
module CapturedFailure =

    let titlePrefix = "Command failed: "
    let descriptionPrefix = "Shell command failed"

    /// True when the title and description were written by the capture hook.
    let isCaptured (failure: FailureRecord) =
        failure.Title.StartsWith(titlePrefix, StringComparison.Ordinal)
        && failure.Description.StartsWith(descriptionPrefix, StringComparison.Ordinal)

/// Parsing helpers for stats date filters.
module StatsWindow =

    /// Parse a date such as 2027-01-01 or a duration such as 24h, 7d or 2w.
    let parseSince (now: DateTimeOffset) (text: string) : Result<DateTimeOffset, string> =
        let trimmed = if isNull text then "" else text.Trim()
        let invalid () =
            Error (sprintf "Invalid since value '%s'. Use a date like 2027-01-01 or a duration like 24h, 7d or 2w." trimmed)
        if trimmed = "" then invalid ()
        else
            let lower = trimmed.ToLowerInvariant()
            let last = lower.[lower.Length - 1]
            let relativeUnit =
                match last with
                | 'h' -> Some (fun (value: float) -> TimeSpan.FromHours value)
                | 'd' -> Some (fun (value: float) -> TimeSpan.FromDays value)
                | 'w' -> Some (fun (value: float) -> TimeSpan.FromDays(value * 7.0))
                | _ -> None
            match relativeUnit with
            | Some fromAmount when lower.Length > 1 ->
                let numberText = lower.Substring(0, lower.Length - 1)
                match Double.TryParse(numberText, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture) with
                | true, value when value > 0.0 ->
                    // Durations that reach past the earliest date are invalid rather than an error.
                    try Ok (now - fromAmount value)
                    with :? OverflowException | :? ArgumentException -> invalid ()
                | _ -> invalid ()
            | _ ->
                match DateTimeOffset.TryParse(trimmed, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AssumeUniversal ||| Globalization.DateTimeStyles.AdjustToUniversal) with
                | true, date -> Ok date
                | _ -> invalid ()

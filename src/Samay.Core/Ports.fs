namespace Samay.Core

open System
open System.Threading
open System.Threading.Tasks

/// Request sent to an LLM provider.
type CompletionRequest = {
    Messages: ChatMessage list
    Tools: ToolSchema list
    Temperature: float
    MaxTokens: int option
}

type CompletionResponse = {
    Content: string
    Model: string
}

/// Port for chat-completion providers (local llama.cpp/Ollama, OpenAI, Anthropic, mock).
type ILLMClient =
    abstract member Model: string
    abstract member CompleteAsync: request: CompletionRequest * ct: CancellationToken -> Task<CompletionResponse>

/// Port for embedding providers (HTTP embedding server, bundled local neural embedder or hash baseline).
type IEmbeddingClient =
    abstract member Dimensions: int
    abstract member EmbedAsync: texts: string list * ct: CancellationToken -> Task<float32 array list>

/// Durable memory store (the "Brain").
type IMemoryStore =
    abstract member InitializeAsync: ct: CancellationToken -> Task<unit>
    abstract member StoreAsync: record: MemoryRecord * ct: CancellationToken -> Task<MemoryRecord>
    abstract member GetAsync: id: string * ct: CancellationToken -> Task<MemoryRecord option>
    abstract member SearchAsync: query: MemoryQuery * ct: CancellationToken -> Task<MemoryHit list>
    abstract member RecentAsync: projectId: string option * limit: int * ct: CancellationToken -> Task<MemoryRecord list>
    /// Recent records excluding the given kinds, newest first.
    abstract member RecentExcludingKindsAsync: projectId: string option * excludeKinds: string list * limit: int * ct: CancellationToken -> Task<MemoryRecord list>
    /// Recent records filtered by an optional kind and excluding other kinds, newest first.
    abstract member RecentFilteredAsync: projectId: string option * kind: string option * excludeKinds: string list * limit: int * ct: CancellationToken -> Task<MemoryRecord list>
    abstract member DeleteAsync: id: string * ct: CancellationToken -> Task<bool>
    /// Every record of the given kinds in a project.
    abstract member ListByKindAsync: projectId: string * kinds: string list * ct: CancellationToken -> Task<MemoryRecord list>
    /// Store records and delete ids as one change: either all of it is saved or none of it.
    abstract member ApplyAsync: upserts: MemoryRecord list * deleteIds: string list * ct: CancellationToken -> Task<unit>

/// Store for verified workflows and failed attempts (self-learning loop).
type ILearningStore =
    abstract member RecordWorkflowAsync: workflow: WorkflowRecord * ct: CancellationToken -> Task<WorkflowRecord>
    abstract member SearchWorkflowsAsync: query: string * projectId: string option * limit: int * ct: CancellationToken -> Task<WorkflowRecord list>
    abstract member GetWorkflowAsync: id: int64 * ct: CancellationToken -> Task<WorkflowRecord option>
    abstract member RecordFailureAsync: failure: FailureRecord * ct: CancellationToken -> Task<FailureRecord>
    abstract member SearchFailuresAsync: query: string * projectId: string option * limit: int * ct: CancellationToken -> Task<FailureRecord list>
    abstract member ListFailuresAsync: projectId: string option * limit: int * ct: CancellationToken -> Task<FailureRecord list>
    abstract member GetFailureAsync: id: int64 * ct: CancellationToken -> Task<FailureRecord option>
    /// Link a failure to the workflow that solved it. Returns false if either is missing or in different projects.
    abstract member LinkFailureToWorkflowAsync: failureId: int64 * workflowId: int64 * ct: CancellationToken -> Task<bool>
    /// Delete a workflow and clear links from failures that pointed to it.
    abstract member DeleteWorkflowAsync: id: int64 * ct: CancellationToken -> Task<bool>
    abstract member DeleteFailureAsync: id: int64 * ct: CancellationToken -> Task<bool>

/// Append-only audit log used by the agent and tools.
type IAuditLog =
    abstract member WriteAsync: event: AuditEvent * ct: CancellationToken -> Task<unit>
    abstract member ListAsync: limit: int * ct: CancellationToken -> Task<AuditEvent list>

/// Aggregate counts and repeat-failure summary.
type IStatsStore =
    abstract member GetProjectStatsAsync: projectId: string option * since: DateTimeOffset option * ct: CancellationToken -> Task<ProjectStats>

/// Consistent database backups.
type IBackupStore =
    abstract member BackupToAsync: destination: string * ct: CancellationToken -> Task<unit>

/// Execution context handed to a tool at invocation time.
type ToolContext = {
    ProjectId: string
    WorkingDirectory: string
    AllowWrite: bool
    AllowShell: bool
    CancellationToken: CancellationToken
}

/// A capability the agent (or an MCP client) can invoke.
type ITool =
    abstract member Schema: ToolSchema
    abstract member ExecuteAsync: arguments: Map<string, string> * context: ToolContext -> Task<ToolResult>

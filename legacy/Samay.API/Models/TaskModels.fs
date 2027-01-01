namespace Samay.API.Models

open System
open System.Text.Json.Serialization
open Samay.Brain

/// Priority levels for task execution
type TaskPriority =
    | Low = 0
    | Normal = 1
    | High = 2
    | Critical = 3

/// Status of a task
type TaskStatus =
    | Pending = 0
    | Running = 1
    | Completed = 2
    | Failed = 3
    | Cancelled = 4

/// Represents a task in the system
type Task = {
    /// Unique identifier for the task
    Id: string
    
    /// Human-readable name of the task
    Name: string
    
    /// Detailed description of the task
    Description: string option
    
    /// Priority level of the task
    Priority: TaskPriority
    
    /// Current status of the task
    Status: TaskStatus
    
    /// When the task was created
    CreatedAt: DateTimeOffset
    
    /// When the task was last updated
    UpdatedAt: DateTimeOffset
    
    /// When the task was completed (if applicable)
    CompletedAt: DateTimeOffset option
    
    /// Error message if the task failed
    Error: string option
    
    /// Additional metadata for the task
    Metadata: Map<string, obj> option
    
    /// Tags for categorizing the task
    Tags: string list
    
    /// ID of the parent task (if this is a subtask)
    ParentTaskId: string option
    
    /// IDs of child tasks
    ChildTaskIds: string list
    
    /// Progress percentage (0-100)
    Progress: int
}

/// Request model for creating a new task
type CreateTaskRequest = {
    /// Human-readable name of the task
    Name: string
    
    /// Detailed description of the task
    Description: string option
    
    /// Priority level of the task
    Priority: TaskPriority option
    
    /// Additional metadata for the task
    Metadata: Map<string, obj> option
    
    /// Tags for categorizing the task
    Tags: string list option
    
    /// ID of the parent task (if this is a subtask)
    ParentTaskId: string option
}

/// Request model for updating a task
type UpdateTaskRequest = {
    /// New name for the task
    Name: string option
    
    /// New description for the task
    Description: string option
    
    /// New priority level for the task
    Priority: TaskPriority option
    
    /// New status for the task
    Status: TaskStatus option
    
    /// New progress percentage
    Progress: int option
    
    /// New error message
    Error: string option
    
    /// New metadata for the task
    Metadata: Map<string, obj> option
    
    /// New tags for the task
    Tags: string list option
}

/// Event types for task notifications
type TaskEventType =
    | Created = 0
    | Updated = 1
    | StatusChanged = 2
    | Deleted = 3
    | ProgressUpdated = 4
    | Error = 5
    | Other = 6

/// Represents a task event for real-time notifications
type TaskEvent = {
    /// Type of event
    EventType: TaskEventType
    
    /// The task associated with this event
    Task: Task
    
    /// When the event occurred
    Timestamp: DateTimeOffset
    
    /// ID of the user who triggered the event
    UserId: string option
    
    /// Additional metadata for the event
    Metadata: Map<string, obj> option
}

/// Response model for paginated task lists
type PaginatedTaskResponse = {
    /// List of tasks
    Items: obj list
    
    /// Total number of tasks
    TotalCount: int
    
    /// Current page number
    Page: int
    
    /// Number of items per page
    PageSize: int
    
    /// Navigation links
    Links: Map<string, string>
}

/// Response model for task operations
type TaskResponse = {
    /// The task data
    Data: obj
    
    /// Any warnings associated with the operation
    Warnings: string list
    
    /// Navigation links
    Links: Map<string, string>
}

/// Response model for task collections
type TaskCollectionResponse = {
    /// List of tasks
    Items: Task list
    
    /// Total number of tasks available
    TotalCount: int
    
    /// Current page number
    Page: int
    
    /// Number of items per page
    PageSize: int
    
    /// Links to related resources
    Links: Map<string, string> option
}

/// Subscription request for task updates
type TaskSubscriptionRequest = {
    /// ID of the task to subscribe to
    TaskId: string
    
    /// Whether to include historical events
    IncludeHistory: bool option
    
    /// Maximum number of historical events to include
    MaxHistory: int option
}

/// Response for task subscriptions
type TaskSubscriptionResponse = {
    /// ID of the subscription
    SubscriptionId: string
    
    /// ID of the task being subscribed to
    TaskId: string
    
    /// When the subscription expires
    ExpiresAt: DateTimeOffset option
    
    /// List of historical events (if requested)
    History: TaskEvent list
}

/// Response model for task status
type TaskStatusResponse = {
    /// ID of the task
    TaskId: string
    
    /// Current status of the task
    Status: string
    
    /// When the status was retrieved
    Timestamp: DateTimeOffset
}

/// Response model for task result
type TaskResultResponse = {
    /// ID of the task
    TaskId: string
    
    /// Whether the task completed successfully
    IsSuccess: bool
    
    /// Result message or error description
    Message: string
    
    /// When the result was retrieved
    Timestamp: DateTimeOffset
}

/// Response model for task events
type TaskEventsResponse = {
    /// List of task events
    Events: obj list
    
    /// Total number of events returned
    TotalCount: int
    
    /// When the events were retrieved
    Timestamp: DateTimeOffset
}

/// DTO for task data transfer
type TaskDto = {
    /// Unique identifier for the task
    Id: string
    
    /// Human-readable name of the task
    Name: string
    
    /// Detailed description of the task
    Description: string
    
    /// Priority level as string (for JSON serialization)
    Priority: string
    
    /// Tags for categorizing the task
    Tags: string[]
    
    /// Due date for the task
    DueDate: DateTime option
    
    /// When the task was created
    CreatedAt: DateTimeOffset option
    
    /// When the task was last updated
    UpdatedAt: DateTimeOffset option
    
    /// Current status of the task
    Status: string
    
    /// Progress percentage (0-100)
    Progress: int
}

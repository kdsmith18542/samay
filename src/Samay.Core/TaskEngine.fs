namespace Samay.Core

open System
open System.Collections.Concurrent
open System.Threading
open System.Threading.Tasks

/// Priority levels for task execution.
type TaskPriority =
    | Low = 0
    | Normal = 1
    | High = 2
    | Critical = 3

/// Status of a task.
type TaskStatus =
    | Pending
    | Running
    | Completed of Result<unit, string>
    | Failed of string
    | Cancelled

/// Declares that a task depends on another task.
type TaskDependency = {
    TaskId: string
    RequiredStatus: TaskStatus
}

/// Metadata describing a task.
type TaskMetadata = {
    Id: string
    Name: string
    Description: string option
    Priority: TaskPriority
    CreatedAt: DateTimeOffset
    StartedAt: DateTimeOffset option
    CompletedAt: DateTimeOffset option
    Dependencies: TaskDependency list
    Tags: string Set
    Timeout: TimeSpan option
    RetryCount: int
    MaxRetries: int
}

/// Execution context passed to a task function.
type TaskContext = {
    TaskId: string
    CancellationToken: CancellationToken
    Dependencies: Map<string, obj>
    Logger: string -> unit
}

type TaskFunc = TaskContext -> Task<Result<unit, string>>

/// A runnable unit of work.
type TaskDefinition = {
    Id: string
    Metadata: TaskMetadata
    Execute: TaskFunc
}

/// Lifecycle events emitted by the engine.
type TaskEvent =
    | TaskStarted of taskId: string * timestamp: DateTimeOffset
    | TaskCompleted of taskId: string * timestamp: DateTimeOffset * result: Result<unit, string>
    | TaskFailed of taskId: string * timestamp: DateTimeOffset * error: string
    | TaskCancelled of taskId: string * timestamp: DateTimeOffset
    | TaskDependencyAdded of taskId: string * dependencyId: string

/// Deterministic, dependency-aware task engine.
/// Tasks run in insertion order once their dependencies have completed.
type TaskEngine(?clock: unit -> DateTimeOffset) =
    let getNow = defaultArg clock (fun () -> DateTimeOffset.UtcNow)
    let tasks = ConcurrentDictionary<string, TaskDefinition>()
    let order = ResizeArray<string>()
    let statuses = ConcurrentDictionary<string, TaskStatus>()
    let events = ConcurrentQueue<TaskEvent>()
    let gate = obj()

    member _.AddTask(task: TaskDefinition) : string =
        let id = if String.IsNullOrWhiteSpace task.Id then Guid.NewGuid().ToString("N") else task.Id
        let metadata = { task.Metadata with Id = id }
        let stored = { task with Id = id; Metadata = metadata }
        lock gate (fun () ->
            if not (tasks.ContainsKey id) then order.Add id
            tasks.[id] <- stored
            statuses.[id] <- TaskStatus.Pending
            for dep in metadata.Dependencies do
                events.Enqueue(TaskDependencyAdded(id, dep.TaskId)))
        id

    member _.GetTaskStatus(taskId: string) : TaskStatus option =
        match statuses.TryGetValue taskId with
        | true, status -> Some status
        | _ -> None

    member _.TaskIds : string list = lock gate (fun () -> order.ToArray() |> List.ofArray)

    member _.GetEvents() : TaskEvent list = events.ToArray() |> List.ofArray

    member private _.ExecuteAttempt(definition: TaskDefinition, ctx: TaskContext, ct: CancellationToken) : Task<Result<unit, string>> = task {
        try
            let exec = definition.Execute ctx
            let! r =
                match definition.Metadata.Timeout with
                | Some timeout -> exec.WaitAsync(timeout, ct)
                | None -> exec
            return r
        with
        | :? TimeoutException -> return Error "Task timed out"
        | :? OperationCanceledException -> return Error "Task cancelled"
        | ex -> return Error ex.Message
    }

    member private this.ExecuteOne(definition: TaskDefinition, retry: int, ct: CancellationToken) : Task<Result<unit, string>> = task {
        statuses.[definition.Metadata.Id] <- TaskStatus.Running
        events.Enqueue(TaskStarted(definition.Metadata.Id, getNow()))
        let ctx = {
            TaskId = definition.Metadata.Id
            CancellationToken = ct
            Dependencies = Map.empty
            Logger = (fun _ -> ())
        }
        let! result = this.ExecuteAttempt(definition, ctx, ct)
        match result with
        | Ok _ ->
            statuses.[definition.Metadata.Id] <- TaskStatus.Completed(Ok ())
            events.Enqueue(TaskCompleted(definition.Metadata.Id, getNow(), Ok ()))
            return result
        | Error err ->
            if retry < definition.Metadata.MaxRetries && not ct.IsCancellationRequested then
                return! this.ExecuteOne(definition, retry + 1, ct)
            else
                if ct.IsCancellationRequested then
                    statuses.[definition.Metadata.Id] <- TaskStatus.Cancelled
                    events.Enqueue(TaskCancelled(definition.Metadata.Id, getNow()))
                else
                    statuses.[definition.Metadata.Id] <- TaskStatus.Failed err
                    events.Enqueue(TaskFailed(definition.Metadata.Id, getNow(), err))
                return result
    }

    /// Run every pending task in dependency order. Failed dependencies cascade to dependents.
    member this.RunAllAsync(?ct: CancellationToken) : Task<unit> = task {
        let ct = defaultArg ct CancellationToken.None
        let mutable progress = true
        let isPending id =
            match statuses.TryGetValue id with
            | true, TaskStatus.Pending -> true
            | _ -> false
        while progress do
            let pending = this.TaskIds |> List.filter isPending
            if pending.IsEmpty then
                progress <- false
            else
                let mutable ranAny = false
                for id in pending do
                    let definition = tasks.[id]
                    let statusOf depId =
                        match statuses.TryGetValue depId with
                        | true, s -> Some s
                        | _ -> None
                    let failedDep =
                        definition.Metadata.Dependencies
                        |> List.tryPick (fun dep ->
                            match statusOf dep.TaskId with
                            | Some (Failed err) -> Some (sprintf "Dependency %s failed: %s" dep.TaskId err)
                            | Some Cancelled -> Some (sprintf "Dependency %s was cancelled" dep.TaskId)
                            | _ -> None)
                    match failedDep with
                    | Some reason ->
                        statuses.[id] <- TaskStatus.Failed reason
                        events.Enqueue(TaskFailed(id, getNow(), reason))
                        ranAny <- true
                    | None ->
                        let ready =
                            definition.Metadata.Dependencies
                            |> List.forall (fun dep ->
                                match statusOf dep.TaskId with
                                | Some (Completed _) -> true
                                | _ -> false)
                        if ready && isPending id then
                            let! _ = this.ExecuteOne(definition, 0, ct)
                            ranAny <- true
                if not ranAny then
                    for id in pending do
                        if isPending id then
                            let reason = "Unresolved task dependencies"
                            statuses.[id] <- TaskStatus.Failed reason
                            events.Enqueue(TaskFailed(id, getNow(), reason))
                    progress <- false
    }

/// Helpers for building task definitions.
module TaskBuilder =

    let createTask (id: string) (name: string) (execute: TaskFunc) : TaskDefinition =
        {
            Id = id
            Metadata = {
                Id = id
                Name = name
                Description = None
                Priority = TaskPriority.Normal
                CreatedAt = DateTimeOffset.UtcNow
                StartedAt = None
                CompletedAt = None
                Dependencies = []
                Tags = Set.empty
                Timeout = None
                RetryCount = 0
                MaxRetries = 0
            }
            Execute = execute
        }

    let withDescription description (task: TaskDefinition) =
        { task with Metadata = { task.Metadata with Description = Some description } }

    let withPriority priority (task: TaskDefinition) =
        { task with Metadata = { task.Metadata with Priority = priority } }

    let withDependency taskId requiredStatus (task: TaskDefinition) =
        { task with
            Metadata = {
                task.Metadata with
                    Dependencies = { TaskId = taskId; RequiredStatus = requiredStatus } :: task.Metadata.Dependencies
            } }

    let withTags (tags: string list) (task: TaskDefinition) =
        { task with Metadata = { task.Metadata with Tags = Set.union task.Metadata.Tags (Set.ofList tags) } }

    let withTimeout (timeout: TimeSpan) (task: TaskDefinition) =
        { task with Metadata = { task.Metadata with Timeout = Some timeout } }

    let withMaxRetries maxRetries (task: TaskDefinition) =
        { task with Metadata = { task.Metadata with MaxRetries = maxRetries } }

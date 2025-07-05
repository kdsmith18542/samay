namespace Samay.Brain

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Threading.Tasks


/// Priority levels for task execution
type TaskPriority =
    | Low = 0
    | Normal = 1
    | High = 2
    | Critical = 3

/// Status of a task
type TaskStatus =
    | Pending
    | Running
    | Completed of Result<unit, string>
    | Failed of string
    | Cancelled

/// Represents a task dependency
type TaskDependency = {
    TaskId: string
    RequiredStatus: TaskStatus
}

/// Task metadata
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

/// Task execution context
type TaskContext = {
    TaskId: string
    CancellationToken: Threading.CancellationToken
    Dependencies: Map<string, obj>
    Logger: string -> unit
}

/// Task execution function
type TaskFunc = TaskContext -> Task<Result<unit, string>>

/// Task definition
type TaskDefinition = {
    Id: string
    Metadata: TaskMetadata
    Execute: TaskFunc
}

/// Task execution event
type TaskEvent =
    | TaskStarted of taskId: string * timestamp: DateTimeOffset
    | TaskCompleted of taskId: string * timestamp: DateTimeOffset * Result<unit, string>
    | TaskFailed of taskId: string * timestamp: DateTimeOffset * error: string
    | TaskCancelled of taskId: string * timestamp: DateTimeOffset
    | TaskDependencyAdded of taskId: string * dependencyId: string
    | TaskPriorityChanged of taskId: string * oldPriority: TaskPriority * newPriority: TaskPriority

/// Task engine that manages task execution
type TaskEngine() =
    let taskQueue = PriorityQueue<TaskDefinition, TaskPriority>()
    let taskStatus = ConcurrentDictionary<string, TaskStatus>()
    let taskDependencies = ConcurrentDictionary<string, TaskDependency list>()
    let taskResults = ConcurrentDictionary<string, Result<unit, string>>()
    let eventChannel = new BlockingCollection<TaskEvent>()
    
    let cts = new Threading.CancellationTokenSource()
    
    let rec processTask (task: TaskDefinition) (retryCount: int) = async {
        try
            // Update task status to Running
            taskStatus.[task.Metadata.Id] <- TaskStatus.Running
            eventChannel.Add(TaskStarted(task.Metadata.Id, DateTimeOffset.UtcNow))
            
            // Check for dependencies
            let deps = taskDependencies.GetOrAdd(task.Metadata.Id, fun _ -> task.Metadata.Dependencies)
            
            // Wait for dependencies to complete
            for dep in deps do
                let rec waitForDependency () = async {
                    match taskStatus.TryGetValue(dep.TaskId) with
                    | true, Completed _ -> return Ok()
                    | true, Failed error -> 
                        // Return error instead of throwing exception
                        return Error $"Dependency {dep.TaskId} failed with error: {error}"
                    | true, Cancelled -> 
                        // Return error instead of throwing exception
                        return Error $"Dependency {dep.TaskId} was cancelled"
                    | _ ->
                        do! Async.Sleep(100)
                        return! waitForDependency ()
                }
                let! dependencyResult = waitForDependency ()
                match dependencyResult with
                | Error error ->
                    // Handle dependency failure by failing the task
                    taskStatus.[task.Metadata.Id] <- TaskStatus.Failed error
                    eventChannel.Add(TaskFailed(task.Metadata.Id, DateTimeOffset.UtcNow, error))
                    return ()
                | Ok _ -> ()
            
            // Execute the task
            let taskContext = {
                TaskId = task.Metadata.Id
                CancellationToken = cts.Token
                Dependencies = deps |> List.map (fun d -> 
                    let result = match taskResults.TryGetValue(d.TaskId) with
                                 | true, value -> value
                                 | false, _ -> Error "Dependency not found"
                    d.TaskId, (box result)) |> Map.ofList
                Logger = printfn "[%s] %s" task.Metadata.Id
            }
            let executionTask = task.Execute taskContext |> Async.AwaitTask

            let! result = 
                match task.Metadata.Timeout with
                | Some timeout ->
                    async {
                        let! resultWithTimeout = Async.StartChild(executionTask, int timeout.TotalMilliseconds)
                        try
                            return! resultWithTimeout
                        with
                        | :? System.TimeoutException ->
                            cts.Cancel()
                            return Error "Task timed out"
                    }
                | None -> executionTask
            
            // Update task status based on result
            match result with
            | Ok _ ->
                taskStatus.[task.Metadata.Id] <- TaskStatus.Completed(Ok ())
                eventChannel.Add(TaskCompleted(task.Metadata.Id, DateTimeOffset.UtcNow, Ok ()))
                return ()
            | Error error ->
                if retryCount < task.Metadata.MaxRetries then
                    do! processTask task (retryCount + 1)
                else
                    taskStatus.[task.Metadata.Id] <- TaskStatus.Failed error
                    eventChannel.Add(TaskFailed(task.Metadata.Id, DateTimeOffset.UtcNow, error))
                    return ()
                
        with
        | :? OperationCanceledException ->
            taskStatus.[task.Metadata.Id] <- TaskStatus.Cancelled
            eventChannel.Add(TaskCancelled(task.Metadata.Id, DateTimeOffset.UtcNow))
            return ()
        | ex ->
            taskStatus.[task.Metadata.Id] <- TaskStatus.Failed ex.Message
            eventChannel.Add(TaskFailed(task.Metadata.Id, DateTimeOffset.UtcNow, ex.Message))
            return ()
    }
    
    /// Start the task engine
    member _.Start() = task {
        while not cts.IsCancellationRequested do
            try
                match taskQueue.TryDequeue() with
                | true, task, _ ->
                    do! processTask task 0
                | _ ->
                    do! Task.Delay(100)
            with ex ->
                printfn "Error in task processing loop: %A" ex
    }
    
    /// Stop the task engine
    member _.Stop() =
        cts.Cancel()
        
    /// Add a new task to the queue
    member _.AddTask(task: TaskDefinition) =
        let metadata = {
            task.Metadata with
                Id = task.Metadata.Id
                CreatedAt = DateTimeOffset.UtcNow
        }
        
        let updatedTask = { task with Metadata = metadata }
        
        // Add to status tracking
        taskStatus.[metadata.Id] <- TaskStatus.Pending
        
        // Add to queue with priority
        taskQueue.Enqueue(updatedTask, metadata.Priority)
        
        // Add dependencies
        if not metadata.Dependencies.IsEmpty then
            taskDependencies.[metadata.Id] <- metadata.Dependencies
            for dep in metadata.Dependencies do
                eventChannel.Add(TaskDependencyAdded(metadata.Id, dep.TaskId))
        
        metadata.Id
    
    /// Get task status
    member _.GetTaskStatus(taskId: string) =
        match taskStatus.TryGetValue(taskId) with
        | true, status -> Some status
        | _ -> None
    
    /// Get task result
    member _.GetTaskResult(taskId: string) =
        match taskResults.TryGetValue(taskId) with
        | true, result -> Some result
        | _ -> None
    
    /// Cancel a running task
    member _.CancelTask(taskId: string) =
        taskStatus.[taskId] <- TaskStatus.Cancelled
        eventChannel.Add(TaskCancelled(taskId, DateTimeOffset.UtcNow))
        cts.Cancel()
    
    /// Get all task events
    member _.GetEvents() =
        eventChannel.GetConsumingEnumerable()
    
    interface IDisposable with
        member _.Dispose() =
            cts.Dispose()
            eventChannel.Dispose()

/// Task builder for creating task definitions
module TaskBuilder =
    /// Create a new task definition
    let createTask id name execute =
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
                MaxRetries = 3
            }
            Execute = execute
        }
    
    /// Set task description
    let withDescription description task = {
        task with
            Metadata = { task.Metadata with Description = Some description }
    }
    
    /// Set task priority
    let withPriority priority task = {
        task with
            Metadata = { task.Metadata with Priority = priority }
    }
    
    /// Add a dependency to the task
    let withDependency taskId requiredStatus task = {
        task with
            Metadata = {
                task.Metadata with
                    Dependencies = {
                        TaskId = taskId
                        RequiredStatus = requiredStatus
                    } :: task.Metadata.Dependencies
            }
    }
    
    /// Add tags to the task
    let withTags (tags: string list) task = {
        task with
            Metadata = {
                task.Metadata with
                    Tags = Set.union task.Metadata.Tags (Set.ofList tags)
            }
    }
    
    /// Set task timeout
    let withTimeout (timeout: TimeSpan) task = {
        task with
            Metadata = { task.Metadata with Timeout = Some timeout }
    }
    
    /// Set maximum number of retries
    let withMaxRetries maxRetries task = {
        task with
            Metadata = { task.Metadata with MaxRetries = maxRetries }
    }



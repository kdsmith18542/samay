namespace Samay.API.Services

open System
open System.Collections.Concurrent
open System.Threading
open System.Threading.Tasks
open Microsoft.Extensions.Logging

/// <summary>
/// Represents a work item in the background task queue
/// </summary>
type BackgroundTask = 
    abstract member ExecuteAsync: CancellationToken -> Task

/// <summary>
/// A simple implementation of a background task
/// </summary>
type BackgroundTaskItem(workItem: Func<CancellationToken, Task>) =
    interface BackgroundTask with
        member _.ExecuteAsync(ct) = workItem(ct)

/// <summary>
/// Interface for the background task queue
/// </summary>
type IBackgroundTaskQueue =
    /// <summary>
    /// Enqueues a background work item
    /// </summary>
    /// <param name="workItem">The work item to enqueue</param>
    abstract member QueueBackgroundWorkItem: workItem:BackgroundTask -> unit
    
    /// <summary>
    /// Dequeues a background work item
    /// </summary>
    /// <param name="cancellationToken">The cancellation token</param>
    /// <returns>The next work item, or null if the queue is empty</returns>
    abstract member DequeueAsync: cancellationToken:CancellationToken -> Task<BackgroundTask>

/// <summary>
/// A background task queue that processes work items in the background
/// </summary>
type BackgroundTaskQueue(logger: ILogger<BackgroundTaskQueue>) =
    let workItems = new BlockingCollection<BackgroundTask>()
    
    /// <summary>
    /// Enqueues a background work item
    /// </summary>
    /// <param name="workItem">The work item to enqueue</param>
    member _.QueueBackgroundWorkItem(workItem: BackgroundTask) =
        if workItem = null then
            raise (ArgumentNullException("workItem"))
        
        workItems.Add(workItem)
        logger.LogInformation("Work item queued")
    
    /// <summary>
    /// Dequeues a background work item
    /// </summary>
    /// <param name="cancellationToken">The cancellation token</param>
    /// <returns>The next work item, or null if the queue is empty</returns>
    member _.DequeueAsync(cancellationToken: CancellationToken) =
        task {
            try
                let workItem = workItems.Take(cancellationToken)
                logger.LogDebug("Work item dequeued")
                return workItem
            with
            | :? OperationCanceledException ->
                logger.LogInformation("Work item dequeue operation was canceled")
                return null
            | ex ->
                logger.LogError(ex, "Error dequeuing work item")
                return null
        }
    
    interface IDisposable with
        member _.Dispose() =
            workItems.Dispose()
    
    interface IBackgroundTaskQueue with
        member this.QueueBackgroundWorkItem(workItem) =
            this.QueueBackgroundWorkItem(workItem)
        
        member this.DequeueAsync(ct) =
            this.DequeueAsync(ct)

/// <summary>
/// A hosted service that processes the background task queue
/// </summary>
type QueuedHostedService(
    logger: ILogger<QueuedHostedService>,
    backgroundTaskQueue: IBackgroundTaskQueue) =
    
    let mutable _executingTask: Task = null
    let _stoppingCts = new CancellationTokenSource()
    
    /// <summary>
    /// Triggered when the application host is ready to start the service
    /// </summary>
    member _.StartAsync(cancellationToken: CancellationToken) =
        logger.LogInformation("Queued Hosted Service is starting.")
        
        // Store the task we're executing
        _executingTask <- ExecuteAsync(_stoppingCts.Token)
        
        // If the task is completed then return it, this will bubble cancellation and failure to the caller
        if _executingTask.IsCompleted then
            _executingTask
        else
            Task.CompletedTask
    
    /// <summary>
    /// Triggered when the application host is performing a graceful shutdown
    /// </summary>
    member _.StopAsync(cancellationToken: CancellationToken) =
        logger.LogInformation("Queued Hosted Service is stopping.")
        
        // Signal cancellation to the executing method
        _stoppingCts.Cancel()
        
        // Wait until the task completes or the stop token triggers
        Task.WhenAny(
            _executingTask,
            Task.Delay(Timeout.Infinite, cancellationToken)
        )
    
    /// <summary>
    /// Executes the background task queue
    /// </summary>
    member private _.ExecuteAsync(stoppingToken: CancellationToken) =
        task {
            while not stoppingToken.IsCancellationRequested do
                try
                    logger.LogDebug("Waiting for next work item...")
                    
                    // Get the next work item from the queue
                    let! workItem = backgroundTaskQueue.DequeueAsync(stoppingToken)
                    
                    if workItem <> null then
                        try
                            logger.LogDebug("Processing work item...")
                            
                            // Execute the work item
                            do! workItem.ExecuteAsync(stoppingToken)
                            
                            logger.LogDebug("Work item processed successfully")
                        with
                        | ex ->
                            logger.LogError(ex, "Error occurred executing work item")
                with
                | :? OperationCanceledException ->
                    // Prevent throwing if stoppingToken was signaled
                    logger.LogInformation("Processing work items was canceled")
                | ex ->
                    logger.LogError(ex, "Error occurred processing work items")
                
                // Add a small delay to prevent tight loops
                do! Task.Delay(1000, stoppingToken)
        }

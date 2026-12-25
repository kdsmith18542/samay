namespace Samay.Brain

open System
open System.Threading.Tasks
open System.Collections.Concurrent
open System.Threading
open Microsoft.Extensions.Logging

/// Error categories for classification and handling
type ErrorCategory =
    | Transient of retryCount: int * maxRetries: int
    | Permanent of reason: string
    | Security of violation: string
    | Configuration of setting: string
    | Resource of resource: string
    | Network of endpoint: string
    | Database of operation: string
    | FileSystem of operation: string
    | Validation of field: string
    | Unknown of details: string

/// Error information with context
type ErrorInfo = {
    Category: ErrorCategory
    Message: string
    Exception: Exception option
    Timestamp: DateTimeOffset
    Context: Map<string, obj>
    RetryCount: int
}

/// Retry policy configuration
type RetryPolicy = {
    MaxRetries: int
    BaseDelayMs: int
    MaxDelayMs: int
    BackoffMultiplier: float
    RetryableExceptions: Type list
}

/// Circuit breaker state
type CircuitBreakerState =
    | Closed
    | Open of openedAt: DateTimeOffset
    | HalfOpen

/// Circuit breaker configuration
type CircuitBreakerConfig = {
    FailureThreshold: int
    RecoveryTimeoutMs: int
    MonitoringPeriodMs: int
}

/// Circuit breaker instance
type CircuitBreaker = {
    mutable State: CircuitBreakerState
    mutable FailureCount: int
    mutable LastFailureTime: DateTimeOffset option
    Config: CircuitBreakerConfig
}

/// Error handling and recovery manager
type ErrorHandler(logger: ILogger) =
    
    let errorHistory = ConcurrentQueue<ErrorInfo>()
    let circuitBreakers = ConcurrentDictionary<string, CircuitBreaker>()
    
    /// Default retry policy
    let defaultRetryPolicy = {
        MaxRetries = 3
        BaseDelayMs = 1000
        MaxDelayMs = 10000
        BackoffMultiplier = 2.0
        RetryableExceptions = [
            typeof<System.Net.Http.HttpRequestException>
            typeof<System.IO.IOException>
            typeof<System.Threading.Tasks.TaskCanceledException>
            typeof<System.TimeoutException>
        ]
    }
    
    /// Default circuit breaker configuration
    let defaultCircuitBreakerConfig = {
        FailureThreshold = 5
        RecoveryTimeoutMs = 60000 // 1 minute
        MonitoringPeriodMs = 30000 // 30 seconds
    }
    
    /// Categorize an exception
    let categorizeException (ex: Exception) : ErrorCategory =
        match ex with
        | :? System.Net.Http.HttpRequestException ->
            Network "HTTP request failed"
        | :? System.IO.IOException ->
            FileSystem "I/O operation failed"
        | :? System.Threading.Tasks.TaskCanceledException ->
            Transient (0, defaultRetryPolicy.MaxRetries)
        | :? System.TimeoutException ->
            Transient (0, defaultRetryPolicy.MaxRetries)
        | :? System.UnauthorizedAccessException ->
            Security "Unauthorized access"
        | :? System.ArgumentException ->
            Validation "Invalid argument"
        | :? System.InvalidOperationException ->
            Permanent "Invalid operation"
        | :? System.NotSupportedException ->
            Permanent "Operation not supported"
        | :? System.OutOfMemoryException ->
            Resource "Out of memory"
        | _ ->
            Unknown ex.Message
    
    /// Calculate delay for retry with exponential backoff
    let calculateRetryDelay (policy: RetryPolicy) (retryCount: int) : int =
        let delay = float policy.BaseDelayMs * (policy.BackoffMultiplier ** float retryCount)
        let jitter = Random().Next(-100, 101) // Add ±100ms jitter
        min (int delay + jitter) policy.MaxDelayMs
    
    /// Check if exception is retryable
    let isRetryableException (policy: RetryPolicy) (ex: Exception) : bool =
        policy.RetryableExceptions |> List.exists (fun t -> t.IsInstanceOfType(ex))
    
    /// Get or create circuit breaker for a key
    let getCircuitBreaker (key: string) : CircuitBreaker =
        circuitBreakers.GetOrAdd(key, fun _ -> {
            State = Closed
            FailureCount = 0
            LastFailureTime = None
            Config = defaultCircuitBreakerConfig
        })
    
    /// Update circuit breaker state
    let updateCircuitBreaker (circuitBreaker: CircuitBreaker) (success: bool) : unit =
        match circuitBreaker.State with
        | Closed ->
            if not success then
                circuitBreaker.FailureCount <- circuitBreaker.FailureCount + 1
                circuitBreaker.LastFailureTime <- Some DateTimeOffset.UtcNow
                
                if circuitBreaker.FailureCount >= circuitBreaker.Config.FailureThreshold then
                    circuitBreaker.State <- Open DateTimeOffset.UtcNow
                    logger.LogWarning("Circuit breaker opened for key after {FailureCount} failures", circuitBreaker.FailureCount)
            else
                circuitBreaker.FailureCount <- 0
                circuitBreaker.LastFailureTime <- None
        
        | Open openedAt ->
            let timeSinceOpen = DateTimeOffset.UtcNow - openedAt
            if timeSinceOpen.TotalMilliseconds >= float circuitBreaker.Config.RecoveryTimeoutMs then
                circuitBreaker.State <- HalfOpen
                logger.LogInformation("Circuit breaker moved to half-open state")
        
        | HalfOpen ->
            if success then
                circuitBreaker.State <- Closed
                circuitBreaker.FailureCount <- 0
                circuitBreaker.LastFailureTime <- None
                logger.LogInformation("Circuit breaker closed after successful operation")
            else
                circuitBreaker.State <- Open DateTimeOffset.UtcNow
                logger.LogWarning("Circuit breaker reopened after failure in half-open state")
    
    /// Execute with retry logic
    member this.ExecuteWithRetry<'T> 
        (operation: unit -> Task<'T>) 
        (policy: RetryPolicy option) 
        (context: Map<string, obj>) : Task<Result<'T, ErrorInfo>> =
        
        let retryPolicy = policy |> Option.defaultValue defaultRetryPolicy
        
        let rec executeWithRetryInternal (retryCount: int) : Task<Result<'T, ErrorInfo>> =
            task {
                try
                    let! result = operation()
                    return Ok result
                with
                | ex ->
                    let errorInfo = {
                        Category = categorizeException ex
                        Message = ex.Message
                        Exception = Some ex
                        Timestamp = DateTimeOffset.UtcNow
                        Context = context
                        RetryCount = retryCount
                    }
                    
                    errorHistory.Enqueue(errorInfo)
                    
                    // Check if we should retry
                    if retryCount < retryPolicy.MaxRetries && isRetryableException retryPolicy ex then
                        let delay = calculateRetryDelay retryPolicy retryCount
                        logger.LogWarning("Retrying operation after {Delay}ms (attempt {RetryCount}/{MaxRetries}): {Error}", 
                            delay, retryCount + 1, retryPolicy.MaxRetries, ex.Message)
                        
                        do! Task.Delay(delay)
                        return! executeWithRetryInternal (retryCount + 1)
                    else
                        logger.LogError(ex, "Operation failed after {RetryCount} retries", retryCount)
                        return Error errorInfo
            }
        
        executeWithRetryInternal 0
    
    /// Execute with circuit breaker pattern
    member this.ExecuteWithCircuitBreaker<'T>
        (key: string)
        (operation: unit -> Task<'T>)
        (context: Map<string, obj>) : Task<Result<'T, ErrorInfo>> =
        
        let circuitBreaker = getCircuitBreaker key
        
        task {
            match circuitBreaker.State with
            | Open openedAt ->
                let timeSinceOpen = DateTimeOffset.UtcNow - openedAt
                if timeSinceOpen.TotalMilliseconds >= float circuitBreaker.Config.RecoveryTimeoutMs then
                    circuitBreaker.State <- HalfOpen
                    logger.LogInformation("Circuit breaker moved to half-open state for key: {Key}", key)
                else
                    let errorInfo = {
                        Category = Permanent "Circuit breaker open"
                        Message = $"Circuit breaker is open for key: {key}"
                        Exception = None
                        Timestamp = DateTimeOffset.UtcNow
                        Context = context
                        RetryCount = 0
                    }
                    return Error errorInfo
            
            | _ -> ()
            
            try
                let! result = operation()
                updateCircuitBreaker circuitBreaker true
                return Ok result
            with
            | ex ->
                let errorInfo = {
                    Category = categorizeException ex
                    Message = ex.Message
                    Exception = Some ex
                    Timestamp = DateTimeOffset.UtcNow
                    Context = context
                    RetryCount = 0
                }
                
                errorHistory.Enqueue(errorInfo)
                updateCircuitBreaker circuitBreaker false
                
                logger.LogError(ex, "Operation failed for circuit breaker key: {Key}", key)
                return Error errorInfo
        }
    
    /// Execute with both retry and circuit breaker
    member this.ExecuteWithResilience<'T>
        (key: string)
        (operation: unit -> Task<'T>)
        (retryPolicy: RetryPolicy option)
        (context: Map<string, obj>) : Task<Result<'T, ErrorInfo>> =
        
        task {
            let! circuitBreakerResult = this.ExecuteWithCircuitBreaker key operation context
            
            match circuitBreakerResult with
            | Ok result -> return Ok result
            | Error errorInfo ->
                match errorInfo.Category with
                | Transient (_, maxRetries) ->
                    // If circuit breaker allows, try with retry
                    let retryPolicy = retryPolicy |> Option.defaultValue defaultRetryPolicy
                    return! this.ExecuteWithRetry operation (Some retryPolicy) context
                | _ ->
                    return Error errorInfo
        }
    
    /// Log error with structured logging
    member this.LogError (errorInfo: ErrorInfo) : unit =
        let contextStr = 
            errorInfo.Context 
            |> Map.toList 
            |> List.map (fun (k, v) -> $"{k}={v}")
            |> String.concat ", "
        
        match errorInfo.Exception with
        | Some ex ->
            logger.LogError(ex, "Error occurred: {Category} - {Message} | Context: {Context} | RetryCount: {RetryCount}", 
                errorInfo.Category, errorInfo.Message, contextStr, errorInfo.RetryCount)
        | None ->
            logger.LogError("Error occurred: {Category} - {Message} | Context: {Context} | RetryCount: {RetryCount}", 
                errorInfo.Category, errorInfo.Message, contextStr, errorInfo.RetryCount)
    
    /// Get error statistics
    member this.GetErrorStatistics() : Map<ErrorCategory, int> =
        errorHistory
        |> Seq.groupBy (fun error -> error.Category)
        |> Seq.map (fun (category, errors) -> category, Seq.length errors)
        |> Map.ofSeq
    
    /// Clear error history
    member this.ClearErrorHistory() : unit =
        while not errorHistory.IsEmpty do
            errorHistory.TryDequeue() |> ignore
    
    /// Get circuit breaker status
    member this.GetCircuitBreakerStatus() : Map<string, CircuitBreakerState> =
        circuitBreakers
        |> Seq.map (fun kvp -> kvp.Key, kvp.Value.State)
        |> Map.ofSeq
    
    /// Reset circuit breaker for a key
    member this.ResetCircuitBreaker (key: string) : unit =
        match circuitBreakers.TryGetValue(key) with
        | true, circuitBreaker ->
            circuitBreaker.State <- Closed
            circuitBreaker.FailureCount <- 0
            circuitBreaker.LastFailureTime <- None
            logger.LogInformation("Circuit breaker reset for key: {Key}", key)
        | false, _ ->
            logger.LogWarning("Circuit breaker not found for key: {Key}", key)

/// Global error handler instance
module ErrorHandling =
    
    let mutable private globalErrorHandler: ErrorHandler option = None
    
    /// Initialize global error handler
    let initialize (logger: ILogger) : unit =
        globalErrorHandler <- Some (ErrorHandler(logger))
    
    /// Get global error handler
    let getErrorHandler() : ErrorHandler option = globalErrorHandler
    
    /// Execute with global error handling
    let executeWithErrorHandling<'T> 
        (operation: unit -> Task<'T>) 
        (context: Map<string, obj>) : Task<Result<'T, ErrorInfo>> =
        
        match globalErrorHandler with
        | Some handler ->
            handler.ExecuteWithRetry operation None context
        | None ->
            task {
                try
                    let! result = operation()
                    return Ok result
                with
                | ex ->
                    let errorInfo = {
                        Category = Unknown ex.Message
                        Message = ex.Message
                        Exception = Some ex
                        Timestamp = DateTimeOffset.UtcNow
                        Context = context
                        RetryCount = 0
                    }
                    return Error errorInfo
            } 
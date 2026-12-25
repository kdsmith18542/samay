namespace Samay.API.Services

open System
open System.Collections.Concurrent
open System.Threading.Tasks
open Samay.Brain
open Samay.API.Models

/// Service for managing tasks in the API
type TaskEngineService() =
    let tasks = ConcurrentDictionary<string, Task>()
    
    /// Get all tasks
    member _.GetAllTasks() = 
        Task.FromResult(tasks.Values |> Seq.toList)
    
    /// Get a task by ID
    member _.GetTask(taskId: string) = 
        Task.FromResult(
            match tasks.TryGetValue(taskId) with
            | true, task -> Some task
            | false, _ -> None
        )
    
    /// Create a new task
    member _.CreateTask(task: Task) = 
        Task.FromResult(
            tasks.AddOrUpdate(task.Id, task, fun _ _ -> task) |> ignore
            task
        )
    
    /// Update an existing task
    member _.UpdateTask(task: Task) = 
        Task.FromResult(
            match tasks.TryGetValue(task.Id) with
            | true, _ ->
                tasks.AddOrUpdate(task.Id, task, fun _ _ -> task) |> ignore
                Ok task
            | false, _ ->
                Error "Task not found"
        )
    
    /// Delete a task
    member _.DeleteTask(taskId: string) = 
        Task.FromResult(
            match tasks.TryRemove(taskId) with
            | true, _ -> Ok()
            | false, _ -> Error "Task not found"
        ) 
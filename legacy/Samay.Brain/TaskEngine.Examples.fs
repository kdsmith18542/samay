namespace Samay.Brain

open System
open System.Threading.Tasks
open FSharp.Control.Tasks

/// Example tasks that demonstrate the task engine capabilities
module TaskExamples =
    open TaskEngine
    
    // Example 1: Simple task that simulates work
    let createSimpleTask id name (delayMs: int) =
        TaskBuilder.createTask id name (fun ctx -> task {
            printfn "[%s] Starting task: %s" id name
            do! Task.Delay(delayMs, ctx.CancellationToken)
            printfn "[%s] Completed task: %s" id name
            return Ok ()
        })
    
    // Example 2: Task that might fail
    let createFailableTask id name (delayMs: int) (shouldFail: bool) =
        TaskBuilder.createTask id name (fun ctx -> task {
            printfn "[%s] Starting failable task: %s" id name
            do! Task.Delay(delayMs / 2, ctx.CancellationToken)
            
            if shouldFail then
                printfn "[%s] Task failed: %s" id name
                return Error "Task failed as requested"
            else
                do! Task.Delay(delayMs / 2, ctx.CancellationToken)
                printfn "[%s] Completed failable task: %s" id name
                return Ok ()
        })
    
    // Example 3: Task with dependencies
    let createDependentTask id name (dependencies: string list) =
        let task = 
            TaskBuilder.createTask id name (fun ctx -> task {
                printfn "[%s] Starting dependent task: %s" id name
                printfn "[%s] Dependencies: %A" id dependencies
                do! Task.Delay(500, ctx.CancellationToken)
                printfn "[%s] Completed dependent task: %s" id name
                return Ok ()
            })
            
        // Add dependencies
        dependencies
        |> List.fold (fun t depId -> 
            TaskBuilder.withDependency depId (TaskStatus.Completed(Ok ())) t
        ) task

/// Example workflow using the task engine
module TaskEngineDemo =
    open System
    open System.Threading
    open System.Threading.Tasks
    
    /// Run a demo of the task engine
    let runDemo() = task {
        use engine = new TaskEngine()
        
        // Start the engine in the background
        let engineTask = Task.Run(fun () -> engine.Start())
        
        try
            // Create some tasks
            let task1 = TaskExamples.createSimpleTask "task1" "Simple Task 1" 1000
            let task2 = TaskExamples.createFailableTask "task2" "Failable Task" 1500 false
            let task3 = TaskExamples.createSimpleTask "task3" "Simple Task 2" 800
            let task4 = TaskExamples.createDependentTask "task4" "Dependent Task" ["task1"; "task2"]
            
            // Add tasks to the engine
            printfn "Adding tasks to the engine..."
            let task1Id = engine.AddTask(task1)
            let task2Id = engine.AddTask(task2)
            let task3Id = engine.AddTask(task3)
            let task4Id = engine.AddTask(task4)
            
            // Monitor task events
            let eventMonitor = task {
                for event in engine.GetEvents() do
                    match event with
                    | TaskStarted (id, _) -> 
                        printfn $"[EVENT] Task started: {id}"
                    | TaskCompleted (id, _, result) -> 
                        printfn $"[EVENT] Task completed: {id} - Result: {result}"
                    | TaskFailed (id, _, error) -> 
                        printfn $"[EVENT] Task failed: {id} - Error: {error}"
                    | TaskCancelled (id, _) -> 
                        printfn $"[EVENT] Task cancelled: {id}"
                    | TaskDependencyAdded (taskId, depId) -> 
                        printfn $"[EVENT] Task {taskId} depends on {depId}"
                    | TaskPriorityChanged (taskId, oldPrio, newPrio) -> 
                        printfn $"[EVENT] Task {taskId} priority changed from {oldPrio} to {newPrio}"
            }
            
            // Wait for all tasks to complete or timeout
            let timeout = TimeSpan.FromSeconds(10)
            let cts = new CancellationTokenSource(timeout)
            
            try
                // Wait for all tasks to complete
                while engine.GetTaskStatus(task1Id) <> Some TaskStatus.Completed ||
                      engine.GetTaskStatus(task2Id) <> Some TaskStatus.Completed ||
                      engine.GetTaskStatus(task3Id) <> Some TaskStatus.Completed ||
                      engine.GetTaskStatus(task4Id) <> Some TaskStatus.Completed do
                    do! Task.Delay(100, cts.Token)
                
                printfn "All tasks completed!"
            with :? TaskCanceledException ->
                printfn "Timeout waiting for tasks to complete"
            
            // Print final status of all tasks
            printfn "\nFinal task status:"
            printfn $"- {task1Id}: {engine.GetTaskStatus(task1Id)}"
            printfn $"- {task2Id}: {engine.GetTaskStatus(task2Id)}"
            printfn $"- {task3Id}: {engine.GetTaskStatus(task3Id)}"
            printfn $"- {task4Id}: {engine.GetTaskStatus(task4Id)}"
            
        finally
            // Clean up
            engine.Stop()
            do! engineTask
    }

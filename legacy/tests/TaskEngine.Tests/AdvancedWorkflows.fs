namespace Samay.Brain.Tests

open System
open System.Threading.Tasks
open FSharp.Control.Tasks
open Samay.Brain.TaskEngine

/// Advanced workflow examples for the task engine
module AdvancedWorkflows =
    open TaskEngine
    
    /// Creates a task that processes a file
    let createFileProcessingTask id inputFile outputFile =
        TaskBuilder.createTask id $"Process {inputFile}" (fun ctx -> task {
            ctx.Logger $"Starting file processing: {inputFile} -> {outputFile}"
            
            // Simulate file processing
            do! Task.Delay(TimeSpan.FromSeconds(1.0), ctx.CancellationToken)
            
            // For demo purposes, just log what we would do
            ctx.Logger $"Would process {inputFile} and write to {outputFile}"
            
            return Ok ()
        })
        |> TaskBuilder.withTags ["file-processing"; "io"]
    
    /// Creates a task that calls an LLM
    let createLLMTask id prompt =
        TaskBuilder.createTask id $"LLM: {prompt.Substring(0, min 20 prompt.Length)}..." (fun ctx -> task {
            ctx.Logger $"Calling LLM with prompt: {prompt}"
            
            // Simulate LLM call
            do! Task.Delay(TimeSpan.FromSeconds(2.0), ctx.CancellationToken)
            
            // For demo, just return a mock response
            let response = $"Mock LLM response to: {prompt}"
            
            // Store the result in the context for dependent tasks
            ctx.Dependencies.["llm_response"] <- response :> obj
            
            return Ok ()
        })
        |> TaskBuilder.withTags ["llm"; "ai"]
        |> TaskBuilder.withPriority TaskPriority.High
    
    /// Creates a task that validates code
    let createCodeValidationTask id code =
        TaskBuilder.createTask id "Validate Code" (fun ctx -> task {
            ctx.Logger "Starting code validation"
            
            // Simulate validation
            do! Task.Delay(TimeSpan.FromSeconds(0.5), ctx.CancellationToken)
            
            // For demo, randomly pass or fail validation
            let isValid = Random().NextDouble() > 0.3
            
            if isValid then
                ctx.Logger "Code validation passed"
                return Ok ()
            else
                let error = "Code validation failed: Syntax error on line 42"
                ctx.Logger error
                return Error error
        })
        |> TaskBuilder.withTags ["validation"; "code"]
        |> TaskBuilder.withMaxRetries 3
    
    /// Creates a workflow that processes multiple files in parallel
    let createParallelFileProcessingWorkflow() =
        let files = ["file1.txt"; "file2.txt"; "file3.txt"; "file4.txt"]
        
        // Create a task for each file
        let fileTasks = 
            files
            |> List.map (fun file ->
                let outputFile = $"{Path.GetFileNameWithoutExtension(file)}_processed{Path.GetExtension(file)}"
                createFileProcessingTask $"process_{file}" file outputFile
            )
        
        // Create a task that depends on all file tasks
        let summaryTask = 
            TaskBuilder.createTask "summary" "Generate Summary" (fun ctx -> task {
                ctx.Logger "Generating summary of all processed files"
                do! Task.Delay(500)
                return Ok ()
            })
            |> TaskBuilder.withDependencies (files |> List.map (fun f -> $"process_{f}" |> fun id -> (id, TaskStatus.Completed(Ok ()))))
        
        fileTasks @ [summaryTask]
    
    /// Creates a workflow that processes files through multiple stages
    let createMultiStageWorkflow() =
        // Stage 1: Process files
        let fileTask1 = createFileProcessingTask "stage1_file1" "input1.txt" "stage1_output1.txt"
        let fileTask2 = createFileProcessingTask "stage1_file2" "input2.txt" "stage1_output2.txt"
        
        // Stage 2: Analyze processed files (depends on stage 1)
        let analysisTask = 
            TaskBuilder.createTask "stage2_analysis" "Analyze Results" (fun ctx -> task {
                ctx.Logger "Analyzing processed files"
                do! Task.Delay(1000)
                return Ok ()
            })
            |> TaskBuilder.withDependency "stage1_file1" (TaskStatus.Completed(Ok ()))
            |> TaskBuilder.withDependency "stage1_file2" (TaskStatus.Completed(Ok ()))
        
        // Stage 3: Generate report (depends on analysis)
        let reportTask =
            TaskBuilder.createTask "stage3_report" "Generate Report" (fun ctx -> task {
                ctx.Logger "Generating final report"
                do! Task.Delay(500)
                return Ok ()
            })
            |> TaskBuilder.withDependency "stage2_analysis" (TaskStatus.Completed(Ok ()))
        
        [fileTask1; fileTask2; analysisTask; reportTask]
    
    /// Creates a workflow with conditional execution paths
    let createConditionalWorkflow() =
        // Initial task
        let initialTask = 
            TaskBuilder.createTask "init" "Initialize Workflow" (fun _ -> task {
                printfn "Workflow initialized"
                return Ok ()
            })
        
        // Decision task (simulates a condition)
        let decisionTask =
            TaskBuilder.createTask "decide" "Make Decision" (fun _ -> task {
                let shouldProceed = Random().NextDouble() > 0.5
                return Ok shouldProceed
            })
            |> TaskBuilder.withDependency "init" (TaskStatus.Completed(Ok ()))
        
        // Path A (taken if decision is true)
        let pathATask =
            TaskBuilder.createTask "path_a" "Execute Path A" (fun _ -> task {
                printfn "Executing Path A"
                return Ok ()
            })
            |> TaskBuilder.withDependency "decide" (TaskStatus.Completed(Ok true))
        
        // Path B (taken if decision is false)
        let pathBTask =
            TaskBuilder.createTask "path_b" "Execute Path B" (fun _ -> task {
                printfn "Executing Path B"
                return Ok ()
            })
            |> TaskBuilder.withDependency "decide" (TaskStatus.Completed(Ok false))
        
        // Final task (depends on either path A or B)
        let finalTask =
            TaskBuilder.createTask "finalize" "Finalize Workflow" (fun _ -> task {
                printfn "Workflow finalized"
                return Ok ()
            })
            |> TaskBuilder.withDependency "path_a" (TaskStatus.Completed(Ok ()))
            |> TaskBuilder.withDependency "path_b" (TaskStatus.Completed(Ok ()))
        
        [initialTask; decisionTask; pathATask; pathBTask; finalTask]
    
    /// Runs all advanced workflow examples
    let runAllExamples() = task {
        let engine = new TaskEngine()
        
        // Start the engine
        let engineTask = Task.Run(fun () -> engine.Start())
        
        try
            // Run parallel file processing workflow
            printfn "\n=== Running Parallel File Processing Workflow ==="
            let parallelTasks = createParallelFileProcessingWorkflow()
            parallelTasks |> List.iter (fun t -> engine.AddTask(t) |> ignore)
            
            // Wait for parallel tasks to complete
            do! Task.Delay(3000)
            
            // Run multi-stage workflow
            printfn "\n=== Running Multi-Stage Workflow ==="
            let multiStageTasks = createMultiStageWorkflow()
            multiStageTasks |> List.iter (fun t -> engine.AddTask(t) |> ignore)
            
            // Wait for multi-stage workflow to complete
            do! Task.Delay(5000)
            
            // Run conditional workflow
            printfn "\n=== Running Conditional Workflow ==="
            let conditionalTasks = createConditionalWorkflow()
            conditionalTasks |> List.iter (fun t -> engine.AddTask(t) |> ignore)
            
            // Wait for conditional workflow to complete
            do! Task.Delay(3000)
            
            // Run a mix of different task types
            printfn "\n=== Running Mixed Task Types ==="
            let llmTask = createLLMTask "llm1" "Explain quantum computing in simple terms"
            let validationTask = createCodeValidationTask "validate1" "def hello(): return 'world'"
            
            engine.AddTask(llmTask) |> ignore
            engine.AddTask(validationTask) |> ignore
            
            // Wait for final tasks to complete
            do! Task.Delay(2000)
            
        finally
            // Clean up
            engine.Stop()
            do! engineTask
    }

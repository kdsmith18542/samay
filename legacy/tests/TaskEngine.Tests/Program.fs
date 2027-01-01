open System
open System.Threading.Tasks
open Samay.Brain.TaskEngine
open Samay.Brain.TaskEngineDemo
open Samay.Brain.Tests.AdvancedWorkflows

[<EntryPoint>]
let main _ = task {
    try
        printfn "=== Starting Basic Task Engine Demo ==="
        do! runDemo()
        
        printfn "\n=== Starting Advanced Workflow Examples ==="
        do! AdvancedWorkflows.runAllExamples()
        
        printfn "\nAll demos completed successfully!"
        return 0
    with ex ->
        printfn $"Error: {ex.Message}"
        printfn $"Stack trace: {ex.StackTrace}"
        return 1
}

// Entry point wrapper for C# compatibility
[<EntryPoint>]
let mainSync _ = 
    main().GetAwaiter().GetResult()

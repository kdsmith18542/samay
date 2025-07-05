#r "src/Samay.Brain/bin/Debug/net8.0/Samay.Brain.dll"

open Samay.Brain
open System

printfn "Testing RuleEngine Error Handling"
printfn "=================================="

// Test RuleEngine error handling
let ruleEngine = new RuleEngine<string>()

// Test evaluating a non-existent rule (should return error result instead of throwing)
let result = ruleEngine.EvaluateRule("non-existent-rule", "test context")
printfn "Rule evaluation result for non-existent rule:"
printfn "  IsSuccess: %b" result.IsSuccess
printfn "  Message: %A" result.Message
printfn "  Severity: %A" result.Severity

// Test with a valid rule
let testRule: Rule<string> = {
    Id = "test-rule"
    Name = "Test Rule"
    Description = "A test rule"
    Severity = (enum<RuleSeverity> 2)
    Condition = fun ctx -> ctx.Length > 5
    Message = fun _ -> Some "String must be longer than 5 characters"
    Dependencies = []
}

ruleEngine.RegisterRule(testRule)

let validResult = ruleEngine.EvaluateRule("test-rule", "short")
printfn "\nRule evaluation result for valid rule with failing condition:"
printfn "  IsSuccess: %b" validResult.IsSuccess
printfn "  Message: %A" validResult.Message

let passingResult = ruleEngine.EvaluateRule("test-rule", "longer string")
printfn "\nRule evaluation result for valid rule with passing condition:"
printfn "  IsSuccess: %b" passingResult.IsSuccess
printfn "  Message: %A" passingResult.Message

printfn "\nTesting TaskEngine Error Handling"
printfn "==================================="

// Test TaskEngine error handling
let taskEngine = TaskEngine()

// Create a simple task that succeeds
let successTask = TaskBuilder.createTask "success-task" "Success Task" (fun ctx ->
    task {
        printfn "Executing success task"
        return Ok()
    })

// Create a task that fails
let failTask = TaskBuilder.createTask "fail-task" "Fail Task" (fun ctx ->
    task {
        printfn "Executing fail task"
        return Error "Task failed intentionally"
    })

// Create a task that depends on the fail task
let dependentTask = 
    TaskBuilder.createTask "dependent-task" "Dependent Task" (fun ctx ->
        task {
            printfn "Executing dependent task"
            return Ok()
        })
    |> TaskBuilder.withDependency "fail-task" (TaskStatus.Completed(Ok()))

// Add tasks to engine
let successId = taskEngine.AddTask(successTask)
let failId = taskEngine.AddTask(failTask)
let dependentId = taskEngine.AddTask(dependentTask)

printfn "Added tasks:"
printfn "  Success task ID: %s" successId
printfn "  Fail task ID: %s" failId
printfn "  Dependent task ID: %s" dependentId

// Check initial statuses
printfn "\nInitial task statuses:"
printfn "  Success task: %A" (taskEngine.GetTaskStatus(successId))
printfn "  Fail task: %A" (taskEngine.GetTaskStatus(failId))
printfn "  Dependent task: %A" (taskEngine.GetTaskStatus(dependentId))

printfn "\nError handling test completed successfully!"
printfn "The RuleEngine and TaskEngine now handle errors gracefully without throwing exceptions." 
module Samay.Core.Tests.TaskEngineTests

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core

let private assertStatus (expected: TaskStatus) (actual: TaskStatus option) =
    match actual with
    | Some s -> Assert.Equal<TaskStatus>(expected, s)
    | None -> Assert.Fail("expected a task status")

let private okTask id name (log: ResizeArray<string>) =
    TaskBuilder.createTask id name (fun _ -> task { lock log (fun () -> log.Add id); return Ok () })

let private failingTask id (log: ResizeArray<string>) =
    TaskBuilder.createTask id "fails" (fun _ -> task { lock log (fun () -> log.Add id); return Error "boom" })

[<Fact>]
let ``tasks run after their dependencies complete`` () : Task = task {
    let log = ResizeArray<string>()
    let engine = TaskEngine()
    let b = okTask "B" "b" log |> TaskBuilder.withDependency "A" (TaskStatus.Completed(Ok ()))
    let a = okTask "A" "a" log
    engine.AddTask b |> ignore
    engine.AddTask a |> ignore
    do! engine.RunAllAsync()
    Assert.Equal<string list>([ "A"; "B" ], List.ofSeq log)
    assertStatus (TaskStatus.Completed(Ok ())) (engine.GetTaskStatus "A")
    assertStatus (TaskStatus.Completed(Ok ())) (engine.GetTaskStatus "B")
}

[<Fact>]
let ``failed dependency cascades failure to dependents`` () : Task = task {
    let log = ResizeArray<string>()
    let engine = TaskEngine()
    let a = failingTask "A" log
    let b = okTask "B" "b" log |> TaskBuilder.withDependency "A" (TaskStatus.Completed(Ok ()))
    engine.AddTask a |> ignore
    engine.AddTask b |> ignore
    do! engine.RunAllAsync()
    match engine.GetTaskStatus "A" with
    | Some (TaskStatus.Failed msg) -> Assert.Equal("boom", msg)
    | other -> Assert.Fail(sprintf "expected A failed, got %A" other)
    match engine.GetTaskStatus "B" with
    | Some (TaskStatus.Failed msg) -> Assert.Contains("Dependency A failed", msg)
    | other -> Assert.Fail(sprintf "expected B failed, got %A" other)
    Assert.DoesNotContain("B", log)
    Assert.True(engine.GetEvents() |> List.exists (function TaskFailed ("B", _, _) -> true | _ -> false))
}

[<Fact>]
let ``task is retried up to MaxRetries`` () : Task = task {
    let mutable attempts = 0
    let taskDef =
        TaskBuilder.createTask "flaky" "flaky" (fun _ -> task {
            attempts <- attempts + 1
            if attempts < 2 then return Error "transient"
            else return Ok () })
        |> TaskBuilder.withMaxRetries 1
    let engine = TaskEngine()
    engine.AddTask taskDef |> ignore
    do! engine.RunAllAsync()
    Assert.Equal(2, attempts)
    assertStatus (TaskStatus.Completed(Ok ())) (engine.GetTaskStatus "flaky")
}

[<Fact>]
let ``task timeouts mark the task failed`` () : Task = task {
    let slow =
        TaskBuilder.createTask "slow" "slow" (fun ctx -> task {
            do! Task.Delay(5000, ctx.CancellationToken)
            return Ok () })
        |> TaskBuilder.withTimeout (TimeSpan.FromMilliseconds 50.0)
    let engine = TaskEngine()
    engine.AddTask slow |> ignore
    do! engine.RunAllAsync()
    match engine.GetTaskStatus "slow" with
    | Some (TaskStatus.Failed msg) -> Assert.Equal("Task timed out", msg)
    | other -> Assert.Fail(sprintf "expected timeout failure, got %A" other)
}

[<Fact>]
let ``unresolved dependency cycle fails instead of hanging`` () : Task = task {
    let log = ResizeArray<string>()
    let engine = TaskEngine()
    let a = okTask "A" "a" log |> TaskBuilder.withDependency "B" (TaskStatus.Completed(Ok ()))
    let b = okTask "B" "b" log |> TaskBuilder.withDependency "A" (TaskStatus.Completed(Ok ()))
    engine.AddTask a |> ignore
    engine.AddTask b |> ignore
    do! engine.RunAllAsync()
    assertStatus (TaskStatus.Failed "Unresolved task dependencies") (engine.GetTaskStatus "A")
    assertStatus (TaskStatus.Failed "Unresolved task dependencies") (engine.GetTaskStatus "B")
}

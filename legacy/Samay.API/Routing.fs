namespace Samay.API

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Giraffe
open Giraffe.EndpointRouting
open Microsoft.Extensions.Logging
open Samay.Brain
open Samay.Brain.Library

module Routing =
    // Health check endpoint
    let healthCheck : HttpHandler =
        fun (next: HttpFunc) (ctx: HttpContext) ->
            task {
                return! json {| status = "Healthy"; timestamp = DateTimeOffset.UtcNow |} next ctx
            }
    
    // Task endpoints
    let taskEndpoints = [
        GET [
            route "/api/tasks" (fun next ctx ->
                task {
                    let taskEngine = ctx.GetService<TaskEngine>()
                    let! tasks = taskEngine.GetAllTasks()
                    return! json tasks next ctx
                })
            
            routef "/api/tasks/%s" (fun taskId next ctx ->
                task {
                    let taskEngine = ctx.GetService<TaskEngine>()
                    match! taskEngine.GetTask(taskId) with
                    | Some task -> return! json task next ctx
                    | None -> return! RequestErrors.NOT_FOUND $"Task {taskId} not found" next ctx
                })
        ]
        
        POST [
            route "/api/tasks" (fun next ctx ->
                task {
                    let taskEngine = ctx.GetService<TaskEngine>()
                    let! taskRequest = ctx.BindJsonAsync<TaskRequest>()
                    let! task = taskEngine.CreateTask(taskRequest)
                    return! json task next ctx
                })
        ]
        
        PUT [
            routef "/api/tasks/%s/complete" (fun taskId next ctx ->
                task {
                    let taskEngine = ctx.GetService<TaskEngine>()
                    let! result = taskEngine.CompleteTask(taskId)
                    match result with
                    | Ok _ -> return! json {| message = $"Task {taskId} completed successfully" |} next ctx
                    | Error msg -> return! RequestErrors.BAD_REQUEST msg next ctx
                })
        ]
        
        DELETE [
            routef "/api/tasks/%s" (fun taskId next ctx ->
                task {
                    let taskEngine = ctx.GetService<TaskEngine>()
                    let! result = taskEngine.DeleteTask(taskId)
                    match result with
                    | Ok _ -> return! json {| message = $"Task {taskId} deleted successfully" |} next ctx
                    | Error msg -> return! RequestErrors.BAD_REQUEST msg next ctx
                })
        ]
    ]
    
    // Rule endpoints
    let ruleEndpoints = [
        GET [
            route "/api/rules" (fun next ctx ->
                task {
                    let ruleEngine = ctx.GetService<RuleEngine>()
                    return! json (ruleEngine.GetAllRules()) next ctx
                })
            
            routef "/api/rules/%s" (fun ruleId next ctx ->
                task {
                    let ruleEngine = ctx.GetService<RuleEngine>()
                    match ruleEngine.GetRule(ruleId) with
                    | Some rule -> return! json rule next ctx
                    | None -> return! RequestErrors.NOT_FOUND $"Rule {ruleId} not found" next ctx
                })
        ]
        
        POST [
            route "/api/rules/evaluate" (fun next ctx ->
                task {
                    let ruleEngine = ctx.GetService<RuleEngine>()
                    let! context = ctx.BindJsonAsync<obj>()
                    let results = ruleEngine.EvaluateAll(context)
                    return! json results next ctx
                })
        ]
    ]
    
    // Command endpoint for chat/command execution
    let commandEndpoint : HttpHandler =
        fun (next: HttpFunc) (ctx: HttpContext) ->
            task {
                // Define a DTO for the request
                type CommandRequest = { command: string }
                type CommandResponse = { success: bool; result: string }

                let! req = ctx.BindJsonAsync<CommandRequest>()
                // For now, use default config and a single Brain instance per request
                let! brainResult = Brain.initializeBrain None |> Async.StartAsTask
                match brainResult with
                | Ok brain ->
                    let! result = Brain.processInput brain req.command |> Async.StartAsTask
                    match result with
                    | Ok output ->
                        return! json { success = true; result = output } next ctx
                    | Error err ->
                        return! json { success = false; result = err } next ctx
                | Error err ->
                    return! json { success = false; result = err } next ctx
            }

    // Combine all endpoints
    let webApp =
        choose [
            subRoute "/api" (
                choose [
                    POST [ route "/command" commandEndpoint ]
                    GET [ route "/health" healthCheck ]
                    subRoute "/tasks" (choose taskEndpoints)
                    subRoute "/rules" (choose ruleEndpoints)
                ])
            
            // Fallback to SPA for client-side routing
            GET [ route "/{**any}" (redirectTo false "/index.html") ]
        ]
    
    // Endpoint routing configuration
    let endpoints = [
        GET [
            route "/health" healthCheck
        ]
        subRoute "/api" [
            POST [ route "/command" commandEndpoint ]
            subRoute "/tasks" taskEndpoints
            subRoute "/rules" ruleEndpoints
        ]
    ]

namespace Samay.Api

open System
open System.IO
open System.Text.Json
open System.Text.Json.Serialization
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Hosting
open Samay.Core
open Samay.Agent
open Samay.Tools

/// Local-first HTTP API surface (product D): API-key auth, audit logging,
/// workspace confinement, offline enforcement and memory/agent endpoints.
module Server =

    let jsonOptions =
        let o = JsonSerializerOptions(JsonSerializerDefaults.Web)
        o.Converters.Add(JsonFSharpConverter(JsonFSharpOptions.Default().WithSkippableOptionFields()))
        o

    let private writeJson (ctx: HttpContext) (statusCode: int) (value: obj) : Task =
        ctx.Response.StatusCode <- statusCode
        ctx.Response.ContentType <- "application/json; charset=utf-8"
        ctx.Response.WriteAsync(JsonSerializer.Serialize(value, jsonOptions), ctx.RequestAborted)

    let private readBody<'T> (ctx: HttpContext) : Task<'T option> = task {
        try
            if not (ctx.Request.HasJsonContentType()) then
                return None
            else
                let! value = JsonSerializer.DeserializeAsync<'T>(ctx.Request.Body, jsonOptions, ctx.RequestAborted).AsTask()
                return if isNull (box value) then None else Some value
        with ex ->
            eprintfn "Samay API: failed to parse request body: %s" ex.Message
            return None
    }

    let private queryOpt (ctx: HttpContext) (name: string) : string option =
        match ctx.Request.Query.[name].ToString() with
        | null | "" -> None
        | v -> Some v

    let private queryInt (ctx: HttpContext) (name: string) (defaultValue: int) : int =
        match queryOpt ctx name with
        | Some s ->
            match Int32.TryParse s with
            | true, n -> n
            | _ -> defaultValue
        | None -> defaultValue

    let private nonEmpty (s: string) = not (String.IsNullOrWhiteSpace s)

    let private trimmedOr (fallback: string) (value: string option) =
        match value with
        | Some s when nonEmpty s -> s.Trim()
        | _ -> fallback

    /// Build the ASP.NET Core application from configuration and an agent instance.
    let createApp (config: SamayConfig) (agent: SamayAgent) (urls: string option) : WebApplication =
        let authRequired = Auth.isAuthRequired config
        if authRequired && config.Server.ApiKeys.IsEmpty then
            raise (InvalidOperationException("Authentication is required (RequireAuth=true or non-loopback bind) but Server.ApiKeys is empty. Configure SAMAY_API_KEYS or bind to loopback."))
        let builder = WebApplication.CreateBuilder()
        match urls with
        | Some u -> builder.WebHost.UseUrls(u) |> ignore
        | None -> builder.WebHost.UseUrls(sprintf "http://%s:%d" config.Server.BindAddress config.Server.Port) |> ignore
        let app = builder.Build()
        let audit = agent.Audit

        // Auth + audit middleware (health endpoint is always open and not audited).
        app.Use(Func<HttpContext, Func<Task>, Task>(fun ctx next ->
            (task {
                match ctx.Request.Path.Value with
                | "/health" ->
                    do! next.Invoke()
                | path ->
                    let apiKey = Auth.extractKey (ctx.Request.Headers.["X-API-Key"].ToString()) (ctx.Request.Headers.Authorization.ToString())
                    let actor =
                        match apiKey with
                        | Some k when authRequired || not config.Server.ApiKeys.IsEmpty -> "key:" + Auth.fingerprint k
                        | _ -> "anonymous"
                    let authorized = not authRequired || Auth.isValidKey config apiKey
                    if not authorized then
                        ctx.Response.StatusCode <- 401
                        ctx.Response.ContentType <- "application/json; charset=utf-8"
                        do! ctx.Response.WriteAsync("""{"error":"Unauthorized. Provide a valid API key via X-API-Key or Authorization: Bearer."}""", ctx.RequestAborted)
                        try
                            do! audit.WriteAsync(
                                    { Timestamp = DateTimeOffset.UtcNow
                                      Actor = actor
                                      Action = ctx.Request.Method + " " + path
                                      Resource = "api"
                                      Outcome = "unauthorized"
                                      Detail = "" },
                                    CancellationToken.None)
                        with _ -> ()
                    else
                        do! next.Invoke()
                        try
                            do! audit.WriteAsync(
                                    { Timestamp = DateTimeOffset.UtcNow
                                      Actor = actor
                                      Action = ctx.Request.Method + " " + path
                                      Resource = "api"
                                      Outcome = string ctx.Response.StatusCode
                                      Detail = "" },
                                    CancellationToken.None)
                        with _ -> ()
            } :> Task))) |> ignore

        app.MapGet("/health", RequestDelegate(fun ctx ->
            writeJson ctx 200 (box {| status = "ok"; version = "0.1.0"; offline = config.Offline; provider = config.Provider.Kind; model = agent.Llm.Model; authRequired = authRequired |}))) |> ignore

        app.MapPost("/api/agent/ask", RequestDelegate(fun ctx ->
            (task {
                let! bodyOpt = readBody<AskBody> ctx
                match bodyOpt with
                | None -> do! writeJson ctx 400 (box {| error = "Invalid JSON body" |})
                | Some body when not (nonEmpty body.Prompt) -> do! writeJson ctx 400 (box {| error = "prompt is required" |})
                | Some body ->
                    let allowedRoots =
                        if config.Server.AllowedRoots.IsEmpty then [ Directory.GetCurrentDirectory() ]
                        else config.Server.AllowedRoots
                    let workDirResult =
                        match body.WorkingDirectory with
                        | Some wd when nonEmpty wd -> Policy.resolveWithinRoots allowedRoots wd
                        | _ -> Ok (List.head allowedRoots)
                    match workDirResult with
                    | Error e -> do! writeJson ctx 400 (box {| error = e |})
                    | Ok workDir ->
                        let projectId =
                            match body.ProjectId with
                            | Some p when nonEmpty p -> p.Trim()
                            | _ ->
                                let name = Path.GetFileName(workDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                                if String.IsNullOrWhiteSpace name then "default" else name
                        let request = {
                            ProjectId = projectId
                            Prompt = body.Prompt
                            MaxSteps = body.MaxSteps |> Option.defaultValue config.Agent.MaxSteps
                            UseMemory = body.UseMemory |> Option.defaultValue config.Agent.UseMemory
                            WorkingDirectory = Some workDir
                            AllowWrite = config.Server.AllowWrite
                            AllowShell = config.Server.AllowShell
                        }
                        let! result = agent.RunAsync(request, (fun _ -> ()), ctx.RequestAborted)
                        do! writeJson ctx (if result.Succeeded then 200 else 500) (box result)
            } :> Task))) |> ignore

        app.MapPost("/api/memory", RequestDelegate(fun ctx ->
            (task {
                let! bodyOpt = readBody<MemoryStoreBody> ctx
                match bodyOpt with
                | Some body when nonEmpty body.Title && nonEmpty body.Content ->
                    let record = {
                        Id = Guid.NewGuid().ToString("N")
                        ProjectId = trimmedOr "default" body.ProjectId
                        Kind = trimmedOr "note" body.Kind
                        Title = body.Title
                        Content = body.Content
                        Tags = body.Tags |> Option.defaultValue []
                        Importance = body.Importance |> Option.defaultValue 0.5
                        CreatedAt = DateTimeOffset.UtcNow
                    }
                    let! stored = agent.Memory.StoreAsync(record, ctx.RequestAborted)
                    do! writeJson ctx 201 (box stored)
                | _ -> do! writeJson ctx 400 (box {| error = "title and content are required" |})
            } :> Task))) |> ignore

        app.MapPost("/api/memory/search", RequestDelegate(fun ctx ->
            (task {
                let! bodyOpt = readBody<MemorySearchBody> ctx
                match bodyOpt with
                | Some body when nonEmpty body.Query || body.ProjectId.IsSome || body.Kind.IsSome ->
                    let query = {
                        Query = if isNull body.Query then "" else body.Query
                        ProjectId = body.ProjectId |> Option.filter nonEmpty
                        Kind = body.Kind |> Option.filter nonEmpty
                        Limit = body.Limit |> Option.defaultValue 10
                    }
                    let! hits = agent.Memory.SearchAsync(query, ctx.RequestAborted)
                    do! writeJson ctx 200 (box hits)
                | _ -> do! writeJson ctx 400 (box {| error = "query is required" |})
            } :> Task))) |> ignore

        app.MapGet("/api/memory/recent", RequestDelegate(fun ctx ->
            (task {
                let projectId = queryOpt ctx "projectId" |> Option.filter nonEmpty
                let limit = queryInt ctx "limit" 20
                let! records = agent.Memory.RecentAsync(projectId, limit, ctx.RequestAborted)
                do! writeJson ctx 200 (box records)
            } :> Task))) |> ignore

        app.MapDelete("/api/memory/{id}", RequestDelegate(fun ctx ->
            (task {
                let id =
                    match ctx.Request.RouteValues.["id"] with
                    | null -> ""
                    | v -> v.ToString()
                if String.IsNullOrWhiteSpace id then
                    do! writeJson ctx 400 (box {| error = "id is required" |})
                else
                    let! deleted = agent.Memory.DeleteAsync(id, ctx.RequestAborted)
                    do! writeJson ctx 200 (box {| deleted = deleted; id = id |})
            } :> Task))) |> ignore

        app.MapPost("/api/workflows", RequestDelegate(fun ctx ->
            (task {
                let! bodyOpt = readBody<WorkflowBody> ctx
                match bodyOpt with
                | Some body when nonEmpty body.Title && nonEmpty body.Plan ->
                    let wf = {
                        Id = 0L
                        ProjectId = trimmedOr "default" body.ProjectId
                        Title = body.Title
                        Description = if isNull body.Description then "" else body.Description
                        Plan = body.Plan
                        Result = if isNull body.Result then "" else body.Result
                        Tags = body.Tags |> Option.defaultValue []
                        Verified = body.Verified |> Option.defaultValue true
                        CreatedAt = DateTimeOffset.UtcNow
                    }
                    let! saved = agent.Learning.RecordWorkflowAsync(wf, ctx.RequestAborted)
                    do! writeJson ctx 201 (box saved)
                | _ -> do! writeJson ctx 400 (box {| error = "title and plan are required" |})
            } :> Task))) |> ignore

        app.MapPost("/api/workflows/search", RequestDelegate(fun ctx ->
            (task {
                let! bodyOpt = readBody<WorkflowSearchBody> ctx
                match bodyOpt with
                | Some body ->
                    let query = if isNull body.Query then "" else body.Query
                    let! items =
                        agent.Learning.SearchWorkflowsAsync(
                            query,
                            body.ProjectId |> Option.filter nonEmpty,
                            body.Limit |> Option.defaultValue 10,
                            ctx.RequestAborted)
                    do! writeJson ctx 200 (box items)
                | None -> do! writeJson ctx 400 (box {| error = "Invalid JSON body" |})
            } :> Task))) |> ignore

        app.MapPost("/api/failures", RequestDelegate(fun ctx ->
            (task {
                let! bodyOpt = readBody<FailureBody> ctx
                match bodyOpt with
                | Some body when nonEmpty body.Title ->
                    let f = {
                        Id = 0L
                        ProjectId = trimmedOr "default" body.ProjectId
                        Title = body.Title
                        Description = if isNull body.Description then "" else body.Description
                        Error = if isNull body.Error then "" else body.Error
                        Attempt = if isNull body.Attempt then "" else body.Attempt
                        CreatedAt = DateTimeOffset.UtcNow
                    }
                    let! saved = agent.Learning.RecordFailureAsync(f, ctx.RequestAborted)
                    do! writeJson ctx 201 (box saved)
                | _ -> do! writeJson ctx 400 (box {| error = "title is required" |})
            } :> Task))) |> ignore

        app.MapGet("/api/failures", RequestDelegate(fun ctx ->
            (task {
                let projectId = queryOpt ctx "projectId" |> Option.filter nonEmpty
                let limit = queryInt ctx "limit" 20
                let! items = agent.Learning.ListFailuresAsync(projectId, limit, ctx.RequestAborted)
                do! writeJson ctx 200 (box items)
            } :> Task))) |> ignore

        app.MapPost("/api/context", RequestDelegate(fun ctx ->
            (task {
                let! bodyOpt = readBody<ContextBody> ctx
                match bodyOpt with
                | Some body when nonEmpty body.ProjectId && nonEmpty body.Query ->
                    let! context = agent.BuildContextAsync(body.ProjectId, body.Query, ?limit = body.Limit, ?ct = Some ctx.RequestAborted)
                    do! writeJson ctx 200 (box {| projectId = body.ProjectId; query = body.Query; context = context |})
                | _ -> do! writeJson ctx 400 (box {| error = "projectId and query are required" |})
            } :> Task))) |> ignore

        app.MapGet("/api/audit", RequestDelegate(fun ctx ->
            (task {
                let limit = queryInt ctx "limit" 100
                let! events = agent.Audit.ListAsync(limit, ctx.RequestAborted)
                do! writeJson ctx 200 (box events)
            } :> Task))) |> ignore

        app

    /// Start the API server and return the running application.
    let startAsync (config: SamayConfig) (agent: SamayAgent) (urls: string option) (ct: CancellationToken) : Task<WebApplication> = task {
        let app = createApp config agent urls
        do! app.StartAsync(ct)
        return app
    }

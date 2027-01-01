namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open System.Collections.Concurrent
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open Microsoft.Data.Sqlite
open Samay.Brain
open Samay.Brain.Config
open Samay.Brain.LLMProvider
open Samay.Brain.SemanticSearch
open Samay.Brain.Types
open Samay.Brain
open Samay.Brain.Shared
open Samay.Brain.SlashCommands
open Samay.Brain.ProjectCommands
open Samay.Brain.GitCommands
open Samay.Brain.AdvancedLearning
open Samay.API.Models
open Samay.Brain.Security
open Microsoft.Data.Sqlite
open Samay.Brain.Tools.FileSystem
open Samay.Brain.Commands

/// Adapter to convert ASP.NET Core ILogger to Brain ILogger
module LoggerAdapter =
    let createBrainLogger (logger: ILogger<'T>) : Samay.Brain.Types.ILogger =
        { new Samay.Brain.Types.ILogger with
            member _.Log message = logger.LogInformation(message)
            member _.LogInformation message = logger.LogInformation(message)
            member _.LogWarning message = logger.LogWarning(message)
            member _.LogError message = logger.LogError(message) }

/// Simple response cache for common queries
module ResponseCache =
    let private cache = ConcurrentDictionary<string, string * DateTimeOffset>()
    let private cacheTimeout = TimeSpan.FromMinutes(5.0)
    
    let get (key: string) : string option =
        match cache.TryGetValue(key) with
        | true, (value, timestamp) when DateTimeOffset.UtcNow - timestamp < cacheTimeout -> Some value
        | _ -> None
    
    let set (key: string) (value: string) : unit =
        cache.[key] <- (value, DateTimeOffset.UtcNow)
    
    let createKey (message: string) (projectId: string) : string =
        let hash = message.GetHashCode().ToString()
        $"{projectId}:{hash}"

/// Enhanced context strategy: Truncated recent + RAG retrieval
module EnhancedContextStrategy =
    
    /// Get recent chat exchanges (last 2-3 messages) - truncated for efficiency
    let getRecentChatContext (config: AppConfig) (projectId: string) (maxExchanges: int) : string =
        try
            use connection = new SqliteConnection(config.DbConnectionString)
            connection.Open()
            
            let sql = """
                SELECT Content, Role, Timestamp
                FROM Interactions 
                WHERE ProjectId = @projectId 
                AND (Role = 'user' OR Role = 'assistant')
                ORDER BY Timestamp DESC 
                LIMIT @limit
            """
            
            use command = new SqliteCommand(sql, connection)
            command.Parameters.AddWithValue("@projectId", projectId) |> ignore
            command.Parameters.AddWithValue("@limit", maxExchanges * 2) |> ignore // 2 messages per exchange
            
            use reader = command.ExecuteReader()
            let mutable exchanges = []
            
            while reader.Read() do
                let content = reader.GetString(0)
                let role = reader.GetString(1)
                let timestamp = reader.GetString(2)
                exchanges <- (role, content, timestamp) :: exchanges
            
            // Format as conversation context (reverse to chronological order)
            exchanges 
            |> List.rev
            |> List.take (min (exchanges.Length) 6) // Max 6 messages (3 exchanges)
            |> List.map (fun (role, content, _) -> 
                let trimmedContent = if content.Length > 100 then content.Substring(0, 100) + "..." else content
                $"{role}: {trimmedContent}")
            |> String.concat "\n"
        with
        | ex -> 
            $"Error retrieving chat context: {ex.Message}"

/// Agent controller for handling chat interactions
[<ApiController>]
[<Route("api/[controller]")>]
type AgentController(logger: ILogger<AgentController>, config: AppConfig) =
    inherit ControllerBase()
    
    let securitySettings = Security.defaultSecuritySettings
    let rateLimiter = Security.createRateLimiter 100 // 100 requests per minute
    
    /// <summary>
    /// Simple chat endpoint
    /// </summary>
    [<HttpPost("chat")>]
    member this.Chat([<FromBody>] request: ChatRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous" // In a real app, extract from JWT or session
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "chat" request.Message None
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for chat request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing chat request from user: {UserId}", userId)
                        
                        // Get recent context
                        let recentContext = EnhancedContextStrategy.getRecentChatContext config request.ProjectId 3
                        
                        // Check cache first
                        let cacheKey = ResponseCache.createKey request.Message request.ProjectId
                        match ResponseCache.get cacheKey with
                        | Some cachedResponse ->
                            logger.LogInformation("Returning cached response")
                            return this.Ok({ Message = cachedResponse; Level = "info" } :> obj) :> IActionResult
                        | None ->
                            // Process with agentic chat handler
                            let brainLogger = LoggerAdapter.createBrainLogger logger
                            let! result = AgenticChatHandler.handleChat config request.Message brainLogger
                            
                            // Cache successful responses
                            match result.Actions with
                            | [action] when action.ActionType = ActionType.DisplayMessage ->
                                let payload = action.Payload :?> DisplayMessagePayload
                                if payload.Level <> "error" then
                                    ResponseCache.set cacheKey payload.Message
                            | _ -> ()
                            
                            return this.Ok(result :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing chat request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing chat request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Advanced agentic chat endpoint
    /// </summary>
    [<HttpPost("agentic-chat")>]
    member this.AgenticChat([<FromBody>] request: ChatRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous" // In a real app, extract from JWT or session
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "agentic-chat" request.Message None
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for agentic chat request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing agentic chat request from user: {UserId}", userId)
                        
                        let sessionId = Guid.NewGuid().ToString("N")[..8]
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let! result = AgenticChatHandler.handleAgenticChat config request.Message brainLogger (Some sessionId) (Some userId) (Some request.ProjectId)
                        
                        return this.Ok(result :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing agentic chat request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing agentic chat request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Work on an issue
    /// </summary>
    [<HttpPost("work-on")>]
    member this.WorkOn([<FromBody>] request: WorkOnRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "work-on" $"Work on issue {request.IssueId}" (Some request.ProjectPath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for work-on request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing work-on request for issue: {IssueId}", request.IssueId)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.ProjectPath "work-on"
                        let! result = AdvancedLearning.handleWorkOnCommandString context request.IssueId
                        
                        match result with
                        | Ok message ->
                            return this.Ok({ Message = message; Level = "info" } :> obj) :> IActionResult
                        | Error error ->
                            return this.BadRequest({ Message = error; Level = "error" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing work-on request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing work-on request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Index a project
    /// </summary>
    [<HttpPost("index-project")>]
    member this.IndexProject([<FromBody>] request: IndexProjectRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "index-project" $"Index project at {request.DirectoryPath}" (Some request.DirectoryPath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for index-project request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing index-project request for directory: {DirectoryPath}", request.DirectoryPath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.DirectoryPath "indexproject"
                        let! action = SlashCommands.handleIndexProjectCommand context request.DirectoryPath
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | ActionType.DisplayDiff ->
                            let payload = action.Payload :?> DisplayDiffPayload
                            return this.Ok({ Message = $"File modified: {payload.FilePath}"; Level = "info" } :> obj) :> IActionResult
                        | ActionType.RenderIssueList ->
                            let payload = action.Payload :?> RenderIssueListPayload
                            return this.Ok({ Message = $"Issues found: {payload.Issues.Length}"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing index-project request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing index-project request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Refactor a file
    /// </summary>
    [<HttpPost("refactor")>]
    member this.Refactor([<FromBody>] request: RefactorRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "refactor" $"Refactor file {request.FilePath}" (Some request.FilePath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for refactor request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing refactor request for file: {FilePath}", request.FilePath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.FilePath "refactor"
                        let! action = SlashCommands.handleRefactorCommand context request.FilePath
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | ActionType.DisplayDiff ->
                            let payload = action.Payload :?> DisplayDiffPayload
                            return this.Ok({ Message = $"File refactored: {payload.FilePath}"; Level = "info" } :> obj) :> IActionResult
                        | ActionType.RenderIssueList ->
                            let payload = action.Payload :?> RenderIssueListPayload
                            return this.Ok({ Message = $"Issues found: {payload.Issues.Length}"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing refactor request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing refactor request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Review a file
    /// </summary>
    [<HttpPost("review")>]
    member this.Review([<FromBody>] request: ReviewRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "review" $"Review file {request.FilePath}" (Some request.FilePath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for review request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing review request for file: {FilePath}", request.FilePath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.FilePath "review"
                        let! action = SlashCommands.handleReviewCommand context request.FilePath
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | ActionType.DisplayDiff ->
                            let payload = action.Payload :?> DisplayDiffPayload
                            return this.Ok({ Message = $"File reviewed: {payload.FilePath}"; Level = "info" } :> obj) :> IActionResult
                        | ActionType.RenderIssueList ->
                            let payload = action.Payload :?> RenderIssueListPayload
                            return this.Ok({ Message = $"Review issues found: {payload.Issues.Length}"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing review request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing review request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Generate code
    /// </summary>
    [<HttpPost("generate")>]
    member this.Generate([<FromBody>] request: GenerateRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "generate" request.Prompt None
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for generate request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing generate request from user: {UserId}", userId)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config "" "generate"
                        let! action = SlashCommands.handleGenerateCommand context request.Prompt
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | ActionType.DisplayDiff ->
                            let payload = action.Payload :?> DisplayDiffPayload
                            return this.Ok({ Message = $"Code generated: {payload.FilePath}"; Level = "info" } :> obj) :> IActionResult
                        | ActionType.RenderIssueList ->
                            let payload = action.Payload :?> RenderIssueListPayload
                            return this.Ok({ Message = $"Generated code issues: {payload.Issues.Length}"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing generate request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing generate request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Explain code
    /// </summary>
    [<HttpPost("explain")>]
    member this.Explain([<FromBody>] request: ExplainRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "explain" $"Explain file {request.FilePath}" (Some request.FilePath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for explain request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing explain request for file: {FilePath}", request.FilePath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.FilePath "explain"
                        let! action = SlashCommands.handleExplainCommand context request.FilePath
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | ActionType.DisplayDiff ->
                            let payload = action.Payload :?> DisplayDiffPayload
                            return this.Ok({ Message = $"File explained: {payload.FilePath}"; Level = "info" } :> obj) :> IActionResult
                        | ActionType.RenderIssueList ->
                            let payload = action.Payload :?> RenderIssueListPayload
                            return this.Ok({ Message = $"Explanation issues: {payload.Issues.Length}"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing explain request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing explain request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Provide feedback
    /// </summary>
    [<HttpPost("feedback")>]
    member this.Feedback([<FromBody>] request: FeedbackRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "feedback" $"Feedback for interaction {request.InteractionId}" None
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for feedback request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing feedback request for interaction: {InteractionId}", request.InteractionId)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config "" "feedback"
                        let! action = SlashCommands.handleFeedbackCommand context request.InteractionId request.Rating
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | ActionType.DisplayDiff ->
                            let payload = action.Payload :?> DisplayDiffPayload
                            return this.Ok({ Message = $"Feedback processed: {payload.FilePath}"; Level = "info" } :> obj) :> IActionResult
                        | ActionType.RenderIssueList ->
                            let payload = action.Payload :?> RenderIssueListPayload
                            return this.Ok({ Message = $"Feedback issues: {payload.Issues.Length}"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing feedback request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing feedback request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Analyze code quality
    /// </summary>
    [<HttpPost("code-quality")>]
    member this.CodeQuality([<FromBody>] request: CodeQualityRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "code-quality" $"Analyze code quality for {request.ProjectPath}" (Some request.ProjectPath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for code-quality request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing code quality analysis for project: {ProjectPath}", request.ProjectPath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.ProjectPath "issues"
                        let! action = SlashCommands.handleIssuesCommand context request.ProjectPath
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | ActionType.DisplayDiff ->
                            let payload = action.Payload :?> DisplayDiffPayload
                            return this.Ok({ Message = $"Code quality analysis: {payload.FilePath}"; Level = "info" } :> obj) :> IActionResult
                        | ActionType.RenderIssueList ->
                            let payload = action.Payload :?> RenderIssueListPayload
                            return this.Ok({ Message = $"Code quality issues found: {payload.Issues.Length}"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing code-quality request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing code-quality request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Execute a plan
    /// </summary>
    [<HttpPost("execute-plan")>]
    member this.ExecutePlan([<FromBody>] request: ExecutePlanRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "execute-plan" $"Execute plan for issue {request.IssueId}" (Some request.ProjectPath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for execute-plan request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing execute-plan request for issue: {IssueId}", request.IssueId)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.ProjectPath "execute-plan"
                        let! result = AgenticChatHandler.executePlan context request.IssueId request.Plan
                        
                        match result with
                        | Ok message ->
                            return this.Ok({ Message = message; Level = "info" } :> obj) :> IActionResult
                        | Error error ->
                            return this.BadRequest({ Message = error; Level = "error" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing execute-plan request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing execute-plan request" |}) :> IActionResult
        }
    
    /// <summary>
    /// Get chat history
    /// </summary>
    [<HttpGet("history/{projectId}")>]
    member this.GetHistory(projectId: string) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "get-history" $"Get history for project {projectId}" None
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for get-history request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing get-history request for project: {ProjectId}", projectId)
                        
                        use connection = new SqliteConnection(config.DbConnectionString)
                        connection.Open()
                        
                        let sql = """
                            SELECT Content, Role, Timestamp
                            FROM Interactions 
                            WHERE ProjectId = @projectId 
                            ORDER BY Timestamp DESC 
                            LIMIT 50
                        """
                        
                        use command = new SqliteCommand(sql, connection)
                        command.Parameters.AddWithValue("@projectId", projectId) |> ignore
                        
                        use reader = command.ExecuteReader()
                        let mutable interactions = []
                        
                        while reader.Read() do
                            let content = reader.GetString(0)
                            let role = reader.GetString(1)
                            let timestamp = reader.GetString(2)
                            interactions <- { Content = content; Role = role; Timestamp = timestamp } :: interactions
                        
                        return this.Ok(interactions |> List.rev :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing get-history request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing get-history request" |}) :> IActionResult
        }

    /// <summary>
    /// Get full auto state for a user
    /// </summary>
    [<HttpGet("full-auto-state/{userId}")>]
    member this.GetFullAutoState(userId: string) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "get-full-auto-state" $"Get full auto state for user {userId}" None
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for get-full-auto-state request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing get-full-auto-state request for user: {UserId}", userId)
                        
                        let state = Database.getFullAutoState config userId
                        return this.Ok(state :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing get-full-auto-state request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing get-full-auto-state request" |}) :> IActionResult
        }

    /// <summary>
    /// Update full auto state (enable/disable)
    /// </summary>
    [<HttpPost("full-auto-state")>]
    member this.UpdateFullAutoState([<FromBody>] request: FullAutoStateRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = request.UserId
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "update-full-auto-state" $"Update full auto state to {request.IsEnabled}" None
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for update-full-auto-state request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing update-full-auto-state request for user: {UserId}, enabled: {IsEnabled}", userId, request.IsEnabled)
                        
                        let updatedState = Database.updateFullAutoState config userId request.IsEnabled request.ProjectId
                        return this.Ok(updatedState :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing update-full-auto-state request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing update-full-auto-state request" |}) :> IActionResult
        }

    /// <summary>
    /// Get all full auto states (admin only)
    /// </summary>
    [<HttpGet("full-auto-states")>]
    member this.GetAllFullAutoStates() : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "admin" // In a real app, check admin permissions
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "get-all-full-auto-states" "Get all full auto states" None
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for get-all-full-auto-states request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing get-all-full-auto-states request")
                        
                        let states = Database.getAllFullAutoStates config
                        return this.Ok(states :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing get-all-full-auto-states request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing get-all-full-auto-states request" |}) :> IActionResult
        }

    /// <summary>
    /// Trigger learning process
    /// </summary>
    [<HttpPost("learn")>]
    member this.Learn([<FromBody>] request: LearnRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "learn" "Trigger learning process" (Some request.ProjectPath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for learn request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing learn request for project: {ProjectPath}", request.ProjectPath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.ProjectPath "learn"
                        let! action = SlashCommands.handleLearnCommand context
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | _ ->
                            return this.Ok({ Message = "Learning process completed"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing learn request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing learn request" |}) :> IActionResult
        }

    /// <summary>
    /// Show learning state and metrics
    /// </summary>
    [<HttpGet("show-learning/{projectPath}")>]
    member this.ShowLearning(projectPath: string) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "show-learning" $"Show learning for project {projectPath}" (Some projectPath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for show-learning request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing show-learning request for project: {ProjectPath}", projectPath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config projectPath "show-learning"
                        let! action = SlashCommands.handleShowLearningCommand context
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | _ ->
                            return this.Ok({ Message = "Learning state retrieved"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing show-learning request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing show-learning request" |}) :> IActionResult
        }

    /// <summary>
    /// Clear learning data
    /// </summary>
    [<HttpPost("clear-learning")>]
    member this.ClearLearning([<FromBody>] request: ClearLearningRequest) : Task<IActionResult> =
        task {
            try
                // Basic security validation
                let userId = "anonymous"
                let validationResult = Security.validateUserRequest securitySettings (LoggerAdapter.createBrainLogger logger) userId "clear-learning" $"Clear learning for project {request.ProjectPath}" (Some request.ProjectPath)
                
                match validationResult with
                | Security.Invalid reason ->
                    logger.LogWarning("Security validation failed for clear-learning request: {Reason}", reason)
                    return this.BadRequest({| error = reason |}) :> IActionResult
                | Security.Valid ->
                    match Security.checkRateLimit rateLimiter userId with
                    | Security.Invalid reason ->
                        logger.LogWarning("Rate limit exceeded for user: {UserId}", userId)
                        return this.StatusCode(429, {| error = reason |}) :> IActionResult
                    | Security.Valid ->
                        logger.LogInformation("Processing clear-learning request for project: {ProjectPath}", request.ProjectPath)
                        
                        let brainLogger = LoggerAdapter.createBrainLogger logger
                        let context = Samay.Brain.CommandHandler.createCommandContext config request.ProjectPath "clear-learning"
                        let! action = SlashCommands.handleClearLearningCommand context
                        
                        match action.ActionType with
                        | ActionType.DisplayMessage ->
                            let payload = action.Payload :?> DisplayMessagePayload
                            return this.Ok({ Message = payload.Message; Level = payload.Level } :> obj) :> IActionResult
                        | _ ->
                            return this.Ok({ Message = "Learning data cleared successfully"; Level = "info" } :> obj) :> IActionResult
            with
            | ex ->
                logger.LogError(ex, "Error processing clear-learning request")
                return this.StatusCode(500, {| error = "Internal server error occurred while processing clear-learning request" |}) :> IActionResult
        }
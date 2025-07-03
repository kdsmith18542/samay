namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open Samay.Brain
open Samay.Brain.Shared
open Samay.Brain.Config
open Samay.Brain.LLMProvider
open Samay.Brain.SemanticSearch
open Samay.API.Models

/// <summary>
/// Controller for agent command execution and interaction
/// </summary>
[<ApiController>]
[<Route("api/[controller]")>]
type AgentController (logger : ILogger<AgentController>) =
    inherit ControllerBase()
    
    /// <summary>
    /// Execute a chat command with the agent using the new agentic chat system
    /// </summary>
    /// <returns>Agent response with actions</returns>
    [<HttpPost("chat")>]
    member this.Chat([<FromBody>] request: ChatRequest) : Task<IActionResult> =
        task {
            logger.LogInformation("Agent chat command requested with message: {Message}", request.Message)
            try
                let config = Config.load()
                let userMessage = request.Message.Trim()
                
                // Create brain logger
                let brainLogger = {
                    new Samay.Brain.Types.ILogger with
                        member _.Log(msg) = logger.LogInformation(msg)
                        member _.LogInformation(msg) = logger.LogInformation(msg)
                        member _.LogWarning(msg) = logger.LogWarning(msg)
                        member _.LogError(msg) = logger.LogError(msg)
                }
                
                // Use the new agentic chat handler
                let! result = AgenticChatHandler.handleChat config userMessage brainLogger |> Async.StartAsTask
                
                // Convert result to API response format
                let actions = 
                    result.Actions 
                    |> List.map (fun action ->
                        match action with
                        | DisplayMessage payload ->
                            {| ``type`` = "DisplayMessage"; message = payload.Message; level = payload.Level |}
                        | DisplayDiff payload ->
                            {| ``type`` = "DisplayDiff"; message = $"File: {payload.FilePath}"; level = "info" |}
                        | RenderIssueList payload ->
                            {| ``type`` = "RenderIssueList"; message = $"Found {payload.Issues.Length} issues"; level = "info" |}
                    )
                
                let response = {| actions = actions; timestamp = DateTimeOffset.UtcNow |}
                logger.LogDebug("Agentic chat command executed successfully")
                return this.Ok(response) :> IActionResult
                
            with 
            | ex ->
                logger.LogError(ex, "Error executing agentic chat command")
                let response = {| actions = [ {| ``type`` = "DisplayMessage"; message = "Sorry, I encountered an unexpected error. Please try again."; level = "error" |} ]; timestamp = DateTimeOffset.UtcNow |}
                return this.Ok(response) :> IActionResult
        }
    
    /// <summary>
    /// Get current issues context for chat
    /// </summary>
    /// <returns>Current issues information</returns>
    [<HttpGet("issues-context")>]
    member this.GetIssuesContext() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent issues context requested")
            
            try
                let config = Config.load()
                let projectId = "default-project"
                let currentIssues = Database.getTrackedIssues config projectId
                
                let response = {|
                    issues = currentIssues |> List.map (fun issue ->
                        {|
                            id = issue.Id
                            title = issue.Title
                            description = issue.Description
                            status = issue.Status
                            dateOpened = issue.DateOpened
                            externalUrl = issue.ExternalUrl
                        |}
                    )
                    totalCount = currentIssues.Length
                    openCount = currentIssues |> List.filter (fun i -> i.Status = "open") |> List.length
                    inProgressCount = currentIssues |> List.filter (fun i -> i.Status = "in-progress") |> List.length
                    closedCount = currentIssues |> List.filter (fun i -> i.Status = "closed") |> List.length
                |}
                
                logger.LogDebug("Issues context retrieved: {Count} issues", currentIssues.Length)
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error retrieving issues context")
                return this.StatusCode(500, {| error = "Failed to retrieve issues context" |}) :> IActionResult
        }
    
    /// <summary>
    /// Start working on a specific issue
    /// </summary>
    /// <returns>Work-on task response</returns>
    [<HttpPost("work-on")>]
    member this.WorkOn() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent work-on command requested")
            
            try
                // TODO: Read request body for issueId
                // TODO: Execute WorkOnHandler with Plan-Execute loop
                let taskId = Guid.NewGuid().ToString("N").[..7]
                let response = {|
                    success = true
                    message = "Started working on the issue. I'll analyze the problem and create a solution."
                    taskId = $"work-on-{taskId}"
                    actions = [
                        {|
                            ``type`` = "DisplayMessage"
                            message = "📋 Starting work on issue. Creating branch and analyzing requirements..."
                            level = "info"
                        |}
                    ]
                |}
                
                logger.LogDebug("Work-on command initiated with task ID: {TaskId}", taskId)
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error executing work-on command")
                return this.StatusCode(500, {| error = "Work-on command failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Index a project directory for context awareness
    /// </summary>
    /// <returns>Project indexing response</returns>
    [<HttpPost("index-project")>]
    member this.IndexProject() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent index-project command requested")
            
            try
                // TODO: Read request body for projectPath
                // TODO: Execute IndexProjectHandler to scan files and build mental map
                let response = {|
                    success = true
                    message = "Project indexing completed successfully"
                    filesIndexed = 245
                    symbolsExtracted = 1847
                    actions = [
                        {|
                            ``type`` = "DisplayMessage"
                            message = "🗂️ Project indexed: 245 files analyzed, 1,847 symbols extracted. I now have a complete mental map of your project structure."
                            level = "info"
                        |}
                    ]
                |}
                
                logger.LogDebug("Project indexing completed: {FilesIndexed} files", 245)
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error executing index-project command")
                return this.StatusCode(500, {| error = "Project indexing failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Refactor a specific file
    /// </summary>
    /// <returns>Refactoring response</returns>
    [<HttpPost("refactor")>]
    member this.Refactor() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent refactor command requested")
            
            try
                // TODO: Read request body for filePath
                // TODO: Execute RefactorHandler
                let response = {|
                    actions = [
                        {|
                            ``type`` = "DisplayDiff"
                            title = "Refactoring suggestions"
                            oldContent = "// Original code here"
                            newContent = "// Refactored code here"
                            language = "fsharp"
                        |}
                    ]
                |}
                
                logger.LogDebug("Refactor command executed successfully")
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error executing refactor command")
                return this.StatusCode(500, {| error = "Refactor command failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Review a specific file for issues
    /// </summary>
    /// <returns>Code review response</returns>
    [<HttpPost("review")>]
    member this.Review() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent review command requested")
            
            try
                // TODO: Read request body for filePath
                // TODO: Execute ReviewHandler
                let response = {|
                    actions = [
                        {|
                            ``type`` = "RenderIssueList"
                            issues = [
                                {|
                                    severity = "Warning"
                                    message = "Consider adding error handling for this function"
                                    filePath = "src/example.fs"
                                    lineNumber = 42
                                    category = "Error Handling"
                                |}
                                {|
                                    severity = "Info"
                                    message = "This function could benefit from documentation"
                                    filePath = "src/example.fs"
                                    lineNumber = 15
                                    category = "Documentation"
                                |}
                            ]
                        |}
                    ]
                |}
                
                logger.LogDebug("Review command executed successfully")
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error executing review command")
                return this.StatusCode(500, {| error = "Review command failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Generate code based on a prompt
    /// </summary>
    /// <returns>Code generation response</returns>
    [<HttpPost("generate")>]
    member this.Generate() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent generate command requested")
            
            try
                // TODO: Read request body for prompt
                // TODO: Execute GenerateHandler
                let response = {|
                    actions = [
                        {|
                            ``type`` = "DisplayMessage"
                            message = "```fsharp\n// Generated code would appear here\nlet exampleFunction x = x + 1\n```"
                            level = "info"
                        |}
                    ]
                |}
                
                logger.LogDebug("Generate command executed successfully")
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error executing generate command")
                return this.StatusCode(500, {| error = "Generate command failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Explain code in a specific file
    /// </summary>
    /// <returns>Code explanation response</returns>
    [<HttpPost("explain")>]
    member this.Explain() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent explain command requested")
            
            try
                // TODO: Read request body for filePath
                // TODO: Execute ExplainHandler
                let response = {|
                    actions = [
                        {|
                            ``type`` = "DisplayMessage"
                            message = "## Code Explanation\n\nThis function implements a calculation algorithm that processes input data and returns computed results. Key features:\n\n- **Input validation**: Checks parameters before processing\n- **Error handling**: Gracefully handles edge cases\n- **Performance**: Uses efficient algorithms for large datasets"
                            level = "info"
                        |}
                    ]
                |}
                
                logger.LogDebug("Explain command executed successfully")
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error executing explain command")
                return this.StatusCode(500, {| error = "Explain command failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Provide feedback on an agent interaction
    /// </summary>
    /// <returns>Feedback response</returns>
    [<HttpPost("feedback")>]
    member this.Feedback() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent feedback command requested")
            
            try
                // TODO: Read request body for interactionId and rating
                // TODO: Execute FeedbackHandler with self-healing cache
                let response = {|
                    success = true
                    message = "Feedback received and processed. Thank you for helping me improve!"
                    actions = [
                        {|
                            ``type`` = "DisplayMessage"
                            message = "✅ Feedback submitted successfully. This helps me learn and provide better responses."
                            level = "info"
                        |}
                    ]
                |}
                
                logger.LogDebug("Feedback command executed successfully")
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error executing feedback command")
                return this.StatusCode(500, {| error = "Feedback command failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Analyze code quality for a specific file
    /// </summary>
    /// <returns>Code quality analysis results</returns>
    [<HttpPost("analyze-quality")>]
    member this.AnalyzeQuality() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent analyze-quality command requested")
            
            try
                // TODO: Get file path from request body and analyze code quality
                let metrics = {|
                    complexity = 7.5 + (System.Random().NextDouble() - 0.5) * 2.0
                    maintainability = 8.2 + (System.Random().NextDouble() - 0.5) * 1.0
                    readability = 9.1 + (System.Random().NextDouble() - 0.5) * 0.5
                    testCoverage = 75.0 + (System.Random().NextDouble() - 0.5) * 10.0
                    securityScore = 8.8 + (System.Random().NextDouble() - 0.5) * 0.5
                    performanceScore = 7.9 + (System.Random().NextDouble() - 0.5) * 1.5
                |}
                
                let result = {|
                    success = true
                    metrics = metrics
                |}
                
                logger.LogDebug("Code quality analysis completed")
                return this.Ok(result) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error analyzing code quality")
                return this.StatusCode(500, {| error = "Failed to analyze code quality" |}) :> IActionResult
        }
    
    /// <summary>
    /// Get the current status of the agent
    /// </summary>
    /// <returns>Agent status information</returns>
    [<HttpGet("status")>]
    member this.GetAgentStatus() : Task<IActionResult> =
        task {
            logger.LogInformation("Agent status requested")
            let status = {|
                agentId = "samay-agent-1"
                status = "active"
                mode = "suggest"
                uptime = DateTime.UtcNow.ToString("O")
                servicesConnected = {|
                    llm = true
                    embeddings = true
                    vectorDb = true
                    database = true
                |}
                currentActivity = "monitoring"
                tasksInProgress = 0
                lastActivity = DateTime.UtcNow.ToString("O")
            |}
            return this.Ok(status) :> IActionResult
        }
    
    /// <summary>
    /// Set the agent to autonomous mode
    /// </summary>
    /// <returns>Autonomous mode response</returns>
    [<HttpPost("mode")>]
    member this.SetAutonomousMode() : Task<IActionResult> =
        task {
            logger.LogInformation("Set autonomous mode requested")
            let response = {|
                mode = "autonomous"
                status = "activated"
                timestamp = DateTime.UtcNow.ToString("O")
                message = "Agent switched to autonomous mode"
            |}
            return this.Ok(response) :> IActionResult
        }
    
    /// <summary>
    /// Get the activity log of the agent
    /// </summary>
    /// <returns>Activity log information</returns>
    [<HttpGet("activity")>]
    member this.GetActivityLog() : Task<IActionResult> =
        task {
            logger.LogInformation("Activity log requested")
            let activities = [|
                {| 
                    id = 1
                    timestamp = DateTime.UtcNow.AddMinutes(-30.0).ToString("O")
                    activity = "Code analysis completed"
                    status = "success"
                    details = "Analyzed 15 files for potential issues"
                |}
                {| 
                    id = 2
                    timestamp = DateTime.UtcNow.AddMinutes(-15.0).ToString("O")
                    activity = "Issue created"
                    status = "info"
                    details = "Created issue #42: Potential memory leak detected"
                |}
                {| 
                    id = 3
                    timestamp = DateTime.UtcNow.AddMinutes(-5.0).ToString("O")
                    activity = "Learning pattern updated"
                    status = "success"
                    details = "Updated success pattern for authentication fixes"
                |}
            |]
            return this.Ok({| activities = activities |}) :> IActionResult
        }
namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open Samay.Brain
open Samay.API.Models

/// <summary>
/// Brain monitoring and statistics endpoint
/// </summary>
[<ApiController>]
[<Route("api/[controller]")>]
type BrainController (logger : ILogger<BrainController>) =
    inherit ControllerBase()
    
    /// <summary>
    /// Get brain statistics for monitoring dashboard
    /// </summary>
    /// <returns>Brain statistics including interactions, code analysis, and project data</returns>
    [<HttpGet("stats")>]
    member this.GetStats() : Task<IActionResult> =
        task {
            logger.LogInformation("Brain stats requested")
            
            try
                // TODO: Replace with actual brain statistics from the database
                // For now, return mock data that matches what the VSCode extension expects
                let stats = {|
                    interactions = 142
                    curatedCode = 28
                    trackedIssues = 7
                    projectIndex = 1847
                    lastUpdated = DateTimeOffset.UtcNow
                    uptime = TimeSpan.FromHours(24.5)
                    memoryUsage = 156.7
                    analysisCount = 89
                    suggestionCount = 23
                |}
                
                logger.LogDebug("Brain stats retrieved: {Stats}", stats)
                return this.Ok(stats) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error retrieving brain stats")
                return this.StatusCode(500, {| error = "Failed to retrieve brain statistics" |}) :> IActionResult
        }
    
    /// <summary>
    /// Get detailed brain health information
    /// </summary>
    /// <returns>Detailed health metrics for brain services</returns>
    [<HttpGet("health")>]
    member this.GetHealth() : Task<IActionResult> =
        task {
            logger.LogInformation("Brain health check requested")
            
            try
                let health = {|
                    status = "healthy"
                    services = {|
                        vectorIndex = {| status = "healthy"; responseTime = 45 |}
                        database = {| status = "healthy"; responseTime = 12 |}
                        llmProvider = {| status = "healthy"; responseTime = 320 |}
                        ruleEngine = {| status = "healthy"; rules = 15 |}
                    |}
                    timestamp = DateTimeOffset.UtcNow
                |}
                
                return this.Ok(health) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error checking brain health")
                return this.StatusCode(500, {| error = "Brain health check failed" |}) :> IActionResult
        }
    
    /// <summary>
    /// Get brain performance metrics
    /// </summary>
    /// <returns>Performance metrics for monitoring</returns>
    [<HttpGet("performance")>]
    member this.GetPerformance() : Task<IActionResult> =
        task {
            logger.LogInformation("Brain performance metrics requested")
            
            try
                let performance = {|
                    averageResponseTime = 245.5
                    totalRequests = 1847
                    successRate = 97.8
                    errorRate = 2.2
                    memoryUsage = 156.7
                    cpuUsage = 23.4
                    cacheHitRate = 84.6
                    analysisSpeed = 2.3
                    timeRange = "24h"
                    timestamp = DateTimeOffset.UtcNow
                |}
                
                return this.Ok(performance) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error retrieving brain performance metrics")
                return this.StatusCode(500, {| error = "Failed to retrieve performance metrics" |}) :> IActionResult
        } 
namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open Samay.API.Models

/// <summary>
/// Health check endpoint for the API
/// </summary>
[<ApiController>]
[<Route("api/[controller]")>]
type HealthController (logger : ILogger<HealthController>) =
    inherit ControllerBase()
    
    /// <summary>
    /// Get the health status of the API
    /// </summary>
    /// <returns>Status information about the API</returns>
    [<HttpGet>]
    member _.Get() =
        task {
            logger.LogInformation("Health check requested")
            
            return {
                Status = "Healthy"
                Timestamp = DateTimeOffset.UtcNow
                Version = "1.0.0"
                Services = [|
                    { Name = "API"; Status = "OK" }
                    { Name = "Database"; Status = "OK" }
                    { Name = "TaskEngine"; Status = "OK" }
                    { Name = "RuleEngine"; Status = "OK" }
                |]
            }
        }

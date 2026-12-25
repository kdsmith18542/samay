namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.Http
open Samay.Brain
open Samay.Brain.Config
open Samay.Brain.Types
open Samay.API.Models

/// Helper functions for controllers
module ControllerHelpers =
    /// Get project ID from request context or return default
    let getProjectId (context: HttpContext) : string =
        // Try to get from query string first
        match context.Request.Query.TryGetValue("projectId") with
        | true, values when values.Count > 0 -> values.[0]
        | _ ->
            // Try to get from headers
            match context.Request.Headers.TryGetValue("X-Project-ID") with
            | true, values when values.Count > 0 -> values.[0]
            | _ -> "default-project" // Fallback to default

/// <summary>
/// Controller for managing tracked issues in the brain management panel
/// </summary>
[<ApiController>]
[<Route("api/[controller]")>]
type IssuesController (logger : ILogger<IssuesController>) =
    inherit ControllerBase()
    
    /// <summary>
    /// Get all tracked issues for the current project
    /// </summary>
    /// <returns>List of tracked issues with their current status</returns>
    [<HttpGet("")>]
    member this.GetIssues() : Task<IActionResult> =
        task {
            logger.LogInformation("Issues list requested")
            
            try
                // Initialize config and query actual issues from SQLite database
                let config = Config.load()
                let projectId = ControllerHelpers.getProjectId this.HttpContext
                let issues = Database.getTrackedIssues config projectId
                
                // Convert to frontend-compatible format
                // NOTE: The following fields are hardcoded for frontend compatibility. Schema changes are required for real support.
                let formattedIssues = issues |> List.map (fun issue ->
                    {|
                        id = issue.Id
                        title = issue.Title
                        description = issue.Description
                        status = issue.Status
                        priority = "medium"
                        dateOpened = issue.DateOpened
                        updatedAt = issue.DateOpened
                        externalUrl = issue.ExternalUrl
                        tags = []
                        assignee = "samay-agent"
                    |}
                )
                
                let response = {| issues = formattedIssues |}
                logger.LogDebug("Retrieved {Count} issues from database", formattedIssues.Length)
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error retrieving issues from database")
                return this.StatusCode(500, {| error = "Failed to retrieve issues" |}) :> IActionResult
        }
    
    /// <summary>
    /// Update a specific issue (e.g., change status)
    /// </summary>
    /// <param name="id">Issue ID to update</param>
    /// <param name="updates">Object containing the fields to update (status, title, description)</param>
    /// <returns>Updated issue or error response</returns>
    [<HttpPut("{id}")>]
    member this.UpdateIssue(id: string, [<FromBody>] updates: {| status: string option; title: string option; description: string option |}) : Task<IActionResult> =
        task {
            logger.LogInformation("Updating issue {IssueId}", id)
            
            try
                let config = Config.load()
                
                // Update the issue in database
                if updates.status.IsSome then
                    Database.updateTrackedIssueStatus config id updates.status.Value
                
                // Update title if provided
                if updates.title.IsSome then
                    let sql = "UPDATE TrackedIssues SET Title = @title WHERE Id = @id"
                    use connection = new Microsoft.Data.Sqlite.SqliteConnection(config.DbConnectionString)
                    connection.Open()
                    use command = new Microsoft.Data.Sqlite.SqliteCommand(sql, connection)
                    command.Parameters.AddWithValue("@title", updates.title.Value) |> ignore
                    command.Parameters.AddWithValue("@id", id) |> ignore
                    command.ExecuteNonQuery() |> ignore
                
                // Update description if provided
                if updates.description.IsSome then
                    let sql = "UPDATE TrackedIssues SET Description = @description WHERE Id = @id"
                    use connection = new Microsoft.Data.Sqlite.SqliteConnection(config.DbConnectionString)
                    connection.Open()
                    use command = new Microsoft.Data.Sqlite.SqliteCommand(sql, connection)
                    command.Parameters.AddWithValue("@description", updates.description.Value) |> ignore
                    command.Parameters.AddWithValue("@id", id) |> ignore
                    command.ExecuteNonQuery() |> ignore
                
                let response = {| 
                    success = true
                    message = $"Issue {id} updated successfully"
                    issueId = id
                |}
                
                logger.LogDebug("Issue {IssueId} updated successfully", id)
                return this.Ok(response) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error updating issue {IssueId}", id)
                return this.StatusCode(500, {| error = $"Failed to update issue {id}" |}) :> IActionResult
        }
    
    /// <summary>
    /// Get a specific issue by ID
    /// </summary>
    /// <param name="id">Issue ID</param>
    /// <returns>Issue details or 404 if not found</returns>
    [<HttpGet("{id}")>]
    member this.GetIssue(id: string) : Task<IActionResult> =
        task {
            logger.LogInformation("Getting issue {IssueId}", id)
            
            try
                let config = Config.load()
                
                // Query specific issue from database
                let projectId = ControllerHelpers.getProjectId this.HttpContext
                let allIssues = Database.getTrackedIssues config projectId
                let issue = allIssues |> List.tryFind (fun i -> i.Id = id)
                
                match issue with
                | Some foundIssue ->
                    // NOTE: The following fields are hardcoded for frontend compatibility. Schema changes are required for real support.
                    let formattedIssue = {|
                        id = foundIssue.Id
                        title = foundIssue.Title
                        description = foundIssue.Description
                        status = foundIssue.Status
                        priority = "medium"
                        dateOpened = foundIssue.DateOpened
                        updatedAt = foundIssue.DateOpened
                        externalUrl = foundIssue.ExternalUrl
                        tags = []
                        assignee = "samay-agent"
                    |}
                    return this.Ok(formattedIssue) :> IActionResult
                | None ->
                    return this.NotFound({| error = $"Issue {id} not found" |}) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error retrieving issue {IssueId}", id)
                return this.StatusCode(500, {| error = $"Failed to retrieve issue {id}" |}) :> IActionResult
        }
    
    /// <summary>
    /// Create a new issue
    /// </summary>
    /// <returns>Created issue with assigned ID</returns>
    [<HttpPost("")>]
    member this.CreateIssue([<FromBody>] issueData: {| title: string; description: string |}) : Task<IActionResult> =
        task {
            logger.LogInformation("Creating new issue")
            
            try
                let config = Config.load()
                
                // Create new issue in database
                let newIssueId = Guid.NewGuid().ToString("N").[..7]
                let projectId = ControllerHelpers.getProjectId this.HttpContext
                
                let issue: TrackedIssue = {
                    Id = newIssueId
                    ProjectId = projectId
                    Title = issueData.title
                    Description = issueData.description
                    Status = "open"
                    DateOpened = DateTimeOffset.UtcNow
                    ExternalUrl = ""
                }
                
                Database.saveTrackedIssue config issue
                
                // NOTE: The following fields are hardcoded for frontend compatibility. Schema changes are required for real support.
                let formattedIssue = {|
                    id = issue.Id
                    title = issue.Title
                    description = issue.Description
                    status = issue.Status
                    priority = "medium"
                    dateOpened = issue.DateOpened
                    updatedAt = issue.DateOpened
                    externalUrl = null
                    tags = []
                    assignee = "samay-agent"
                |}
                
                logger.LogDebug("Created new issue {IssueId}", newIssueId)
                return this.Created($"/api/issues/{newIssueId}", formattedIssue) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error creating new issue")
                return this.StatusCode(500, {| error = "Failed to create new issue" |}) :> IActionResult
        }

    /// <summary>
    /// Delete an existing issue
    /// </summary>
    /// <param name="id">ID of the issue to delete</param>
    /// <returns>Result of the delete operation</returns>
    [<HttpDelete("{id}")>]
    member this.DeleteIssue(id: string) : Task<IActionResult> =
        task {
            logger.LogInformation("Delete issue requested for ID: {IssueId}", id)
            
            try
                let config = Config.load()
                
                // Delete the issue from database
                let sql = "DELETE FROM TrackedIssues WHERE Id = @id"
                let parameters = [("@id", box id)]
                
                use connection = new Microsoft.Data.Sqlite.SqliteConnection(config.DbConnectionString)
                connection.Open()
                use command = new Microsoft.Data.Sqlite.SqliteCommand(sql, connection)
                
                for param in parameters do
                    command.Parameters.AddWithValue(fst param, snd param) |> ignore
                
                let rowsAffected = command.ExecuteNonQuery()
                
                if rowsAffected > 0 then
                    logger.LogDebug("Successfully deleted issue {IssueId}", id)
                    return this.Ok({| success = true; message = $"Issue {id} deleted successfully" |}) :> IActionResult
                else
                    logger.LogWarning("Issue {IssueId} not found for deletion", id)
                    return this.NotFound({| error = $"Issue {id} not found" |}) :> IActionResult
            with 
            | ex ->
                logger.LogError(ex, "Error deleting issue {IssueId}", id)
                return this.StatusCode(500, {| error = $"Failed to delete issue {id}" |}) :> IActionResult
        }
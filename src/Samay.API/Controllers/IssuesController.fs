namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open Samay.Brain
open Samay.Brain.Config
open Samay.Brain.Types
open Samay.API.Models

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
                let projectId = "default-project" // TODO: Get from request context
                let issues = Database.getTrackedIssues config projectId
                
                // Convert to frontend-compatible format
                let formattedIssues = issues |> List.map (fun issue ->
                    {|
                        id = issue.Id
                        title = issue.Title
                        description = issue.Description
                        status = issue.Status
                        priority = "medium" // TODO: Add priority field to database
                        dateOpened = issue.DateOpened
                        updatedAt = issue.DateOpened // TODO: Add updatedAt field to database
                        externalUrl = if String.IsNullOrEmpty(issue.ExternalUrl) then null else issue.ExternalUrl
                        tags = [] // TODO: Add tags field to database
                        assignee = "samay-agent" // TODO: Add assignee field to database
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
                
                // TODO: Add more update fields as needed
                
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
                let projectId = "default-project" // TODO: Get from request context
                let allIssues = Database.getTrackedIssues config projectId
                let issue = allIssues |> List.tryFind (fun i -> i.Id = id)
                
                match issue with
                | Some foundIssue ->
                    let formattedIssue = {|
                        id = foundIssue.Id
                        title = foundIssue.Title
                        description = foundIssue.Description
                        status = foundIssue.Status
                        priority = "medium" // TODO: Add priority field to database
                        dateOpened = foundIssue.DateOpened
                        updatedAt = foundIssue.DateOpened // TODO: Add updatedAt field to database
                        externalUrl = if String.IsNullOrEmpty(foundIssue.ExternalUrl) then null else foundIssue.ExternalUrl
                        tags = [] // TODO: Add tags field to database
                        assignee = "samay-agent" // TODO: Add assignee field to database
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
                let projectId = "default-project" // TODO: Get from request context
                
                let issue: TrackedIssue = {
                    Id = newIssueId
                    ProjectId = projectId
                    Title = issueData.title
                    Description = issueData.description
                    Status = "open"
                    DateOpened = DateTimeOffset.UtcNow
                    ExternalUrl = ""
                    GeneratedPlan = None
                }
                
                Database.saveTrackedIssue config issue
                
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
    /// Update the status of an existing issue
    /// </summary>
    /// <param name="id">ID of the issue to update</param>
    /// <returns>Result of the update operation</returns>
    [<HttpPut("{id}")>]
    member this.UpdateIssueStatus(id: int) : Task<IActionResult> =
        task {
            logger.LogInformation($"Update issue status requested for ID: {id}")
            // TODO: Implement logic to update issue status
            return this.Ok() :> IActionResult
        }

    /// <summary>
    /// Delete an existing issue
    /// </summary>
    /// <param name="id">ID of the issue to delete</param>
    /// <returns>Result of the delete operation</returns>
    [<HttpDelete("{id}")>]
    member this.DeleteIssue(id: int) : Task<IActionResult> =
        task {
            logger.LogInformation($"Delete issue requested for ID: {id}")
            // TODO: Implement logic to delete an issue
            return this.Ok() :> IActionResult
        }
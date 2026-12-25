namespace Samay.API.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.AspNetCore.Authorization
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.Http
open Samay.Brain
open Samay.API.Models
open Samay.API.Services

/// <summary>
/// REST API controller for managing business rules
/// Provides comprehensive CRUD operations and rule evaluation capabilities
/// Follows RESTful conventions and includes proper error handling, logging, and authentication
/// </summary>
[<ApiController>]
[<Route("api/[controller]")>]
[<Authorize(Roles = "Admin")>]
type RuleController(
    logger: ILogger<RuleController>,
    ruleEngine: RuleEngine<obj>) =
    inherit ControllerBase()
    
    /// <summary>
    /// Retrieves all rules with optional filtering capabilities
    /// </summary>
    /// <param name="isActive">Optional filter by active status</param>
    /// <param name="ruleType">Optional filter by rule type</param>
    /// <param name="tag">Optional filter by tag</param>
    /// <returns>List of rules matching the specified filters</returns>
    [<HttpGet>]
    [<ProducesResponseType(typeof<{| Items: Rule list; TotalCount: int |}>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.GetRules(
        [<FromQuery>] ?isActive: bool,
        [<FromQuery>] ?ruleType: string,
        [<FromQuery>] ?tag: string) : Task<ActionResult<{| Items: Rule list; TotalCount: int |}>> =
        task {
            try
                logger.LogInformation("Retrieving rules with filters - isActive: {IsActive}, ruleType: {RuleType}, tag: {Tag}",
                    isActive |> Option.map string |> Option.defaultValue "any",
                    ruleType |> Option.defaultValue "any",
                    tag |> Option.defaultValue "any")
                
                let brainRules = ruleEngine.GetAllRules()
                let apiRules = brainRules |> List.map RuleConverter.toApiRule
                
                // Apply optional filters
                let filteredRules = 
                    apiRules
                    |> List.filter (fun r -> 
                        match isActive with 
                        | Some active -> r.IsActive = active 
                        | None -> true)
                    |> List.filter (fun r -> 
                        match ruleType with 
                        | Some rt -> r.RuleType = rt 
                        | None -> true)
                    |> List.filter (fun r -> 
                        match tag with 
                        | Some t -> r.Tags |> List.contains t 
                        | None -> true)
                
                logger.LogDebug("Retrieved {Count} rules after filtering", filteredRules.Length)
                return {| Items = filteredRules; TotalCount = filteredRules.Length |}
                
            with ex ->
                logger.LogError(ex, "Error retrieving rules")
                return ActionResult<{| Items: Rule list; TotalCount: int |}>(this.StatusCode(500, {| message = "Internal server error occurred while retrieving rules" |}))
        }
    
    /// <summary>
    /// Retrieves a specific rule by its unique identifier
    /// </summary>
    /// <param name="id">The unique identifier of the rule</param>
    /// <returns>The requested rule if found</returns>
    [<HttpGet("{id}")>]
    [<ProducesResponseType(typeof<Rule>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status404NotFound)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.GetRule(id: string) : Task<ActionResult<Rule>> =
        task {
            try
                logger.LogInformation("Retrieving rule with ID: {RuleId}", id)
                
                match ruleEngine.GetRule(id) with
                | Some brainRule ->
                    let apiRule = RuleConverter.toApiRule brainRule
                    logger.LogDebug("Successfully retrieved rule: {RuleName}", apiRule.Name)
                    return apiRule
                | None ->
                    logger.LogWarning("Rule not found with ID: {RuleId}", id)
                    return ActionResult<Rule>(this.NotFound({| message = $"Rule with ID {id} not found" |}))
                    
            with ex ->
                logger.LogError(ex, "Error retrieving rule with ID: {RuleId}", id)
                return ActionResult<Rule>(this.StatusCode(500, {| message = "Internal server error occurred while retrieving rule" |}))
        }
    
    /// <summary>
    /// Creates a new rule with automatic ID generation
    /// </summary>
    /// <param name="request">The rule creation request containing all necessary data</param>
    /// <returns>The created rule with assigned ID and metadata</returns>
    [<HttpPost>]
    [<ProducesResponseType(typeof<Rule>, StatusCodes.Status201Created)>]
    [<ProducesResponseType(StatusCodes.Status400BadRequest)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.CreateRule([<FromBody>] request: CreateRuleRequest) : Task<ActionResult<Rule>> =
        task {
            try
                logger.LogInformation("Creating new rule: {RuleName}", request.Name)
                
                let ruleId = Guid.NewGuid().ToString("N")
                
                // Convert API model to Brain model with function-based architecture
                let brainRule = {
                    Id = ruleId
                    Name = request.Name
                    Description = request.Description
                    Severity = 
                        match request.Severity with
                        | Samay.API.Models.RuleSeverity.Info -> Samay.Brain.RuleSeverity.Info
                        | Samay.API.Models.RuleSeverity.Warning -> Samay.Brain.RuleSeverity.Warning
                        | Samay.API.Models.RuleSeverity.Error -> Samay.Brain.RuleSeverity.Error
                        | Samay.API.Models.RuleSeverity.Critical -> Samay.Brain.RuleSeverity.Critical
                        | _ -> Samay.Brain.RuleSeverity.Info // Default to Info for unknown values
                    Condition = fun _ -> true // Default always-true condition; to be customized later
                    Message = fun _ -> request.ErrorMessage
                    Dependencies = []
                }
                
                ruleEngine.AddRule(brainRule)
                
                let apiRule = RuleConverter.toApiRule brainRule
                let location = $"/api/rules/{ruleId}"
                
                logger.LogInformation("Successfully created rule with ID: {RuleId}", ruleId)
                return ActionResult<Rule>(this.Created(location, apiRule))
                
            with ex ->
                logger.LogError(ex, "Error creating rule: {RuleName}", request.Name)
                return ActionResult<Rule>(this.StatusCode(500, {| message = "Internal server error occurred while creating rule" |}))
        }
    
    /// <summary>
    /// Updates an existing rule with partial data support
    /// </summary>
    /// <param name="id">The ID of the rule to update</param>
    /// <param name="request">The rule update request with optional fields</param>
    /// <returns>The updated rule with new data</returns>
    [<HttpPut("{id}")>]
    [<ProducesResponseType(typeof<Rule>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status400BadRequest)>]
    [<ProducesResponseType(StatusCodes.Status404NotFound)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.UpdateRule(id: string, [<FromBody>] request: UpdateRuleRequest) : Task<ActionResult<Rule>> =
        task {
            try
                logger.LogInformation("Updating rule with ID: {RuleId}", id)
                
                match ruleEngine.GetRule(id) with
                | Some existingRule ->
                    let updatedRule = {
                        existingRule with
                            Name = request.Name |> Option.defaultValue existingRule.Name
                            Description = request.Description |> Option.defaultValue existingRule.Description
                            Severity = 
                                request.Severity 
                                |> Option.map (fun s ->
                                    match s with
                                    | Samay.API.Models.RuleSeverity.Info -> Samay.Brain.RuleSeverity.Info
                                    | Samay.API.Models.RuleSeverity.Warning -> Samay.Brain.RuleSeverity.Warning
                                    | Samay.API.Models.RuleSeverity.Error -> Samay.Brain.RuleSeverity.Error
                                    | Samay.API.Models.RuleSeverity.Critical -> Samay.Brain.RuleSeverity.Critical
                                    | _ -> Samay.Brain.RuleSeverity.Info) // Default to Info for unknown values
                                |> Option.defaultValue existingRule.Severity
                    }
                    
                    ruleEngine.UpdateRule(updatedRule)
                    let apiRule = RuleConverter.toApiRule updatedRule
                    
                    logger.LogInformation("Successfully updated rule: {RuleId}", id)
                    return apiRule
                    
                | None ->
                    logger.LogWarning("Attempted to update non-existent rule: {RuleId}", id)
                    return ActionResult<Rule>(this.NotFound({| message = $"Rule with ID {id} not found" |}))
                    
            with ex ->
                logger.LogError(ex, "Error updating rule with ID: {RuleId}", id)
                return ActionResult<Rule>(this.StatusCode(500, {| message = "Internal server error occurred while updating rule" |}))
        }
    
    /// <summary>
    /// Deletes a rule permanently from the system
    /// </summary>
    /// <param name="id">The ID of the rule to delete</param>
    /// <returns>No content response on successful deletion</returns>
    [<HttpDelete("{id}")>]
    [<ProducesResponseType(StatusCodes.Status204NoContent)>]
    [<ProducesResponseType(StatusCodes.Status404NotFound)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.DeleteRule(id: string) : Task<IActionResult> =
        task {
            try
                logger.LogInformation("Deleting rule with ID: {RuleId}", id)
                
                match ruleEngine.GetRule(id) with
                | Some _ ->
                    ruleEngine.RemoveRule(id)
                    logger.LogInformation("Successfully deleted rule: {RuleId}", id)
                    return this.NoContent()
                | None ->
                    logger.LogWarning("Attempted to delete non-existent rule: {RuleId}", id)
                    return this.NotFound({| message = $"Rule with ID {id} not found" |})
                    
            with ex ->
                logger.LogError(ex, "Error deleting rule with ID: {RuleId}", id)
                return this.StatusCode(500, {| message = "Internal server error occurred while deleting rule" |})
        }
    
    /// <summary>
    /// Evaluates rules against a provided context with comprehensive reporting
    /// </summary>
    /// <param name="request">The evaluation request containing context and optional rule filters</param>
    /// <returns>Detailed evaluation results with summary statistics</returns>
    [<HttpPost("evaluate")>]
    [<ProducesResponseType(typeof<EvaluateRulesResponse>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status400BadRequest)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.EvaluateRules([<FromBody>] request: EvaluateRulesRequest) : Task<ActionResult<EvaluateRulesResponse>> =
        task {
            try
                logger.LogInformation("Evaluating rules against provided context")

                let brainResults = 
                    match request.RuleIds with
                    | Some ruleIds -> 
                        logger.LogDebug("Evaluating specific rules: {RuleIds}", String.Join(", ", ruleIds))
                        ruleIds 
                        |> List.choose ruleEngine.GetRule 
                        |> List.map (fun rule -> ruleEngine.Evaluate(rule, request.Context))
                    | None -> 
                        logger.LogDebug("Evaluating all active rules")
                        ruleEngine.EvaluateAll(request.Context)

                let apiResults = brainResults |> List.map RuleConverter.toApiEvaluationResult

                // Calculate comprehensive summary statistics
                let total = apiResults.Length
                let passed = apiResults |> List.filter (fun r -> r.IsSuccess) |> List.length
                let failed = total - passed
                let warnings = apiResults |> List.filter (fun r -> r.Severity = Samay.API.Models.RuleSeverity.Warning) |> List.length
                let errors = apiResults |> List.filter (fun r -> r.Severity >= Samay.API.Models.RuleSeverity.Error) |> List.length

                let summary =
                    [ "total", total
                      "passed", passed
                      "failed", failed
                      "warnings", warnings
                      "errors", errors ]
                    |> Map.ofList

                let response = {
                    IsValid = (failed = 0)
                    Results = apiResults
                    Summary = summary
                    Timestamp = DateTimeOffset.UtcNow
                }

                logger.LogInformation(
                    "Rule evaluation completed - Total: {Total}, Passed: {Passed}, Failed: {Failed}",
                    total, passed, failed)
                return response
            with ex ->
                logger.LogError(ex, "Error during rule evaluation")
                return ActionResult<EvaluateRulesResponse>(this.BadRequest({| message = "Error occurred during rule evaluation"; error = ex.Message |}))
        }
    
    /// <summary>
    /// Validates data against rules with categorized messaging
    /// </summary>
    /// <param name="request">The validation request containing data and optional configuration</param>
    /// <returns>Validation results with categorized error, warning, and info messages</returns>
    [<HttpPost("validate")>]
    [<ProducesResponseType(typeof<ValidateDataResponse>, StatusCodes.Status200OK)>]
    [<ProducesResponseType(StatusCodes.Status400BadRequest)>]
    [<ProducesResponseType(StatusCodes.Status500InternalServerError)>]
    member this.ValidateData([<FromBody>] request: ValidateDataRequest) : Task<ActionResult<ValidateDataResponse>> =
        task {
            try
                logger.LogInformation("Validating data against rules")
                
                let brainResults = 
                    match request.RuleIds with
                    | Some ruleIds -> 
                        logger.LogDebug("Validating against specific rules: {RuleIds}", String.Join(", ", ruleIds))
                        ruleIds 
                        |> List.choose ruleEngine.GetRule 
                        |> List.map (fun rule -> ruleEngine.Evaluate(rule, request.Data))
                    | None -> 
                        logger.LogDebug("Validating against all active rules")
                        ruleEngine.EvaluateAll(request.Data)
                
                let apiResults = brainResults |> List.map RuleConverter.toApiEvaluationResult
                
                // Categorize messages by severity for better user experience
                let errors = 
                    apiResults 
                    |> List.filter (fun r -> not r.IsSuccess && r.Severity >= Samay.API.Models.RuleSeverity.Error) 
                    |> List.choose (fun r -> r.Message)
                
                let warnings = 
                    apiResults 
                    |> List.filter (fun r -> not r.IsSuccess && r.Severity = Samay.API.Models.RuleSeverity.Warning) 
                    |> List.choose (fun r -> r.Message)
                
                let info = 
                    apiResults 
                    |> List.filter (fun r -> r.Severity = Samay.API.Models.RuleSeverity.Info) 
                    |> List.choose (fun r -> r.Message)
                
                let response = {
                    IsValid = errors.IsEmpty
                    Errors = errors
                    Warnings = warnings
                    Info = info
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                logger.LogInformation("Data validation completed - Valid: {IsValid}, Errors: {ErrorCount}, Warnings: {WarningCount}", 
                    response.IsValid, errors.Length, warnings.Length)
                
                // Return appropriate HTTP status based on validation result and client preference
                if not response.IsValid && (request.ThrowOnFailure |> Option.defaultValue false) then
                    return ActionResult<ValidateDataResponse>(this.BadRequest(response))
                else
                    return response
                    
            with ex ->
                logger.LogError(ex, "Error during data validation")
                return ActionResult<ValidateDataResponse>(this.BadRequest({| message = "Error occurred during data validation"; error = ex.Message |}))
        }
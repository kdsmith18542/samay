namespace Samay.API.Controllers

open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open System.Threading.Tasks
open Samay.Brain
open Samay.Brain.Types

[<ApiController>]
[<Route("api/learning")>]
type LearningController(logger: ILogger<LearningController>, config: AppConfig) =
    inherit ControllerBase()

    [<HttpPost("workflows/verified")>]
    member this.LogVerifiedWorkflow([<FromBody>] workflow: VerifiedWorkflow) : IActionResult =
        try
            LearningEngine.recordSuccessfulWorkflow config workflow
            logger.LogInformation("Successfully logged verified workflow for issue {IssueId}", workflow.SolvedIssueId)
            this.Ok("Workflow logged successfully") :> IActionResult
        with
        | ex ->
            logger.LogError(ex, "Failed to log verified workflow")
            this.BadRequest("Failed to log workflow") :> IActionResult

    [<HttpGet("workflows/search")>]
    member this.SearchWorkflows([<FromQuery>] query: string) : IActionResult =
        try
            let similarWorkflows = WorkflowAnalyzer.matchWorkflows config query
            let recommendations = WorkflowAnalyzer.recommendSolutions config query
            this.Ok({| workflows = similarWorkflows; recommendations = recommendations |}) :> IActionResult
        with
        | ex ->
            logger.LogError(ex, "Failed to search workflows")
            this.BadRequest("Failed to search workflows") :> IActionResult

    [<HttpPost("failures")>]
    member this.LogFailedAttempt([<FromBody>] attempt: Database.FailedAttempts.FailedAttempt) : IActionResult =
        try
            LearningEngine.recordFailedAttempt config attempt
            logger.LogInformation("Successfully logged failed attempt: {Reason}", attempt.ReasonForFailure)
            this.Ok("Failed attempt logged successfully") :> IActionResult
        with
        | ex ->
            logger.LogError(ex, "Failed to log failed attempt")
            this.BadRequest("Failed to log failed attempt") :> IActionResult

    [<HttpGet("stats")>]
    member this.GetLearningMetrics() : IActionResult =
        try
            let metrics = LearningEngine.getLearningMetrics config
            this.Ok(metrics) :> IActionResult
        with
        | ex ->
            logger.LogError(ex, "Failed to get learning metrics")
            this.BadRequest("Failed to get learning metrics") :> IActionResult

    [<HttpPost("analyze/failures")>]
    member this.AnalyzeFailures([<FromBody>] code: string) : IActionResult =
        try
            let prediction = FailurePredictor.predictFailureLikelihood config code
            let recommendations = FailurePredictor.generatePreventionRecommendations config code
            this.Ok({| prediction = prediction; recommendations = recommendations |}) :> IActionResult
        with
        | ex ->
            logger.LogError(ex, "Failed to analyze failures")
            this.BadRequest("Failed to analyze failures") :> IActionResult

    [<HttpGet("patterns/success")>]
    member this.GetSuccessPatterns() : IActionResult =
        try
            let workflows = Database.getVerifiedWorkflowsByIssueId config ""
            let patterns = WorkflowAnalyzer.analyzeSuccessPatterns workflows
            this.Ok(patterns) :> IActionResult
        with
        | ex ->
            logger.LogError(ex, "Failed to get success patterns")
            this.BadRequest("Failed to get success patterns") :> IActionResult

    [<HttpGet("patterns/failure")>]
    member this.GetFailurePatterns() : IActionResult =
        try
            let patterns = FailurePredictor.identifyFailurePatterns config
            this.Ok(patterns) :> IActionResult
        with
        | ex ->
            logger.LogError(ex, "Failed to get failure patterns")
            this.BadRequest("Failed to get failure patterns") :> IActionResult

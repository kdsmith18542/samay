namespace Samay.Brain

open System
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.Database

module LearningEngine =

    /// Analyze successful workflows and extract patterns
    let analyzeVerifiedWorkflows (config: AppConfig) =
        let workflows = Database.getAllVerifiedWorkflows config
        workflows
        |> List.map (fun w -> {
            Pattern = w.GeneratedPlan
            SuccessRate = 1.0
            Context = w.OriginalIssueDescription
            Solution = w.FinalCorrectCode
        })

    /// Predict potential failures based on past attempts
    let predictFailures (config: AppConfig) (currentCode: string) =
        let dbConfig = { DbConfig.ConnectionString = config.DbConnectionString }
        let failedAttempts = Database.FailedAttempts.queryFailedAttempts dbConfig currentCode
        failedAttempts
        |> List.map (fun f -> {
            FailurePattern = f.FailedCodeSnippet
            Reason = f.ReasonForFailure
            Probability = 0.7 // Calculate based on similarity
        })

    /// Learn from successful resolution
    let recordSuccessfulWorkflow (config: AppConfig) (workflow: VerifiedWorkflow) =
        Database.saveVerifiedWorkflow config workflow
        printfn $"Recorded successful workflow for issue {workflow.SolvedIssueId}"

    /// Learn from failed attempt
    let recordFailedAttempt (config: AppConfig) (attempt: Database.FailedAttempts.FailedAttempt) =
        let dbConfig = { DbConfig.ConnectionString = config.DbConnectionString }
        Database.FailedAttempts.saveFailedAttempt dbConfig attempt
        printfn $"Recorded failed attempt: {attempt.ReasonForFailure}"

    /// Get learning metrics and insights
    let getLearningMetrics (config: AppConfig) =
        let totalWorkflows = Database.getAllVerifiedWorkflows config |> List.length
        let totalFailures = Database.FailedAttempts.queryFailedAttempts { DbConfig.ConnectionString = config.DbConnectionString } "" |> List.length
        {
            TotalSuccessfulWorkflows = totalWorkflows
            TotalFailedAttempts = totalFailures
            SuccessRate = if totalFailures > 0 then float totalWorkflows / float (totalWorkflows + totalFailures) else 1.0
            LearningTrends = []
        }


namespace Samay.Brain

open System
open System.Text.RegularExpressions
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.Database

module FailurePredictor =

    /// Common failure patterns in code
    let commonFailurePatterns = [
        ("null_reference", Regex(@"\.(?!.*\?\.).*", RegexOptions.IgnoreCase))
        ("array_bounds", Regex(@"\[\s*\d+\s*\]", RegexOptions.IgnoreCase))
        ("division_by_zero", Regex(@"/\s*0\s*[^.]", RegexOptions.IgnoreCase))
        ("infinite_loop", Regex(@"while\s*\(\s*true\s*\)", RegexOptions.IgnoreCase))
        ("resource_leak", Regex(@"new\s+\w+\(.*\)(?!.*\.close\(\)|.*\.dispose\(\))", RegexOptions.IgnoreCase))
        ("sql_injection", Regex(@""".*\+.*"".*sql", RegexOptions.IgnoreCase))
    ]

    /// Get suggestions for preventing specific failures
    let getFailureSuggestions (patternName: string) =
        match patternName with
        | "null_reference" -> ["Use null-conditional operators (?.)"; "Add null checks before accessing properties"]
        | "array_bounds" -> ["Check array length before accessing elements"; "Use proper bounds checking"]
        | "division_by_zero" -> ["Check denominator before division"; "Handle edge cases with zero values"]
        | "infinite_loop" -> ["Ensure loop conditions will eventually become false"; "Add break conditions"]
        | "resource_leak" -> ["Use using statements for disposable resources"; "Implement proper cleanup in finally blocks"]
        | "sql_injection" -> ["Use parameterized queries"; "Validate and sanitize user input"]
        | _ -> ["Review code for potential issues"]

    /// Analyze code for potential failure patterns
    let analyzeCodeForFailures (code: string) =
        commonFailurePatterns
        |> List.choose (fun (patternName, regex) ->
            let matches = regex.Matches(code)
            if matches.Count > 0 then
                Some {
                    PatternName = patternName
                    RiskLevel = 
                        match patternName with
                        | "sql_injection" | "resource_leak" -> HighRisk
                        | "null_reference" | "array_bounds" -> MediumRisk
                        | _ -> LowRisk
                    Occurrences = matches.Count
                    Suggestions = getFailureSuggestions patternName
                }
            else None)

    /// Identify patterns that lead to failures based on historical data
    let identifyFailurePatterns (config: AppConfig) =
        let dbConfig = { Database.DbConfig.ConnectionString = config.DbConnectionString }
        let failedAttempts = Database.FailedAttempts.queryFailedAttempts dbConfig ""
        failedAttempts
        |> List.groupBy (fun f -> f.ReasonForFailure)
        |> List.map (fun (reason, group) -> {
            FailureReason = reason
            Frequency = List.length group
            CommonCodePatterns = group |> List.map (fun f -> f.FailedCodeSnippet) |> List.distinct
            PreventionStrategies = getFailureSuggestions reason
        })
        |> List.sortByDescending (fun p -> p.Frequency)

    /// Predict likelihood of failure for given code
    let predictFailureLikelihood (config: AppConfig) (code: string) =
        let codeAnalysis = analyzeCodeForFailures code
        let historicalFailures = identifyFailurePatterns config
        
        let riskScore = 
            codeAnalysis
            |> List.sumBy (fun analysis -> 
                match analysis.RiskLevel with
                | HighRisk -> analysis.Occurrences * 3
                | MediumRisk -> analysis.Occurrences * 2
                | LowRisk -> analysis.Occurrences * 1)
        
        let maxRiskScore = 100.0
        let probability = min 1.0 (float riskScore / maxRiskScore)
        let riskLevel = if probability > 0.7 then HighRisk elif probability > 0.4 then MediumRisk else LowRisk
        
        {
            FailureProbability = probability
            RiskLevel = riskLevel
            PotentialIssues = codeAnalysis |> List.map (fun a -> a.PatternName)
            PreventionRecommendations = codeAnalysis |> List.collect (fun a -> a.Suggestions)
            IdentifiedRisks = codeAnalysis
            RecommendedActions = codeAnalysis |> List.collect (fun a -> a.Suggestions)
            HistoricalContext = historicalFailures |> List.take 3
        }

    /// Generate failure prevention recommendations
    let generatePreventionRecommendations (config: AppConfig) (codeContext: string) =
        let prediction = predictFailureLikelihood config codeContext
        if prediction.FailureProbability > 0.5 then
            {
                Priority = "High"
                Recommendations = prediction.RecommendedActions
                CodeReview = "Immediate code review recommended"
                Testing = "Comprehensive testing required before deployment"
            }
        elif prediction.FailureProbability > 0.3 then
            {
                Priority = "Medium"
                Recommendations = prediction.RecommendedActions
                CodeReview = "Code review recommended"
                Testing = "Additional testing recommended"
            }
        else
            {
                Priority = "Low"
                Recommendations = ["Standard code review practices"]
                CodeReview = "Standard review process"
                Testing = "Standard testing coverage"
            }

// Define types for failure prediction
type RiskLevel = HighRisk | MediumRisk | LowRisk

    type FailureRisk = {
        PatternName: string
        RiskLevel: RiskLevel
        Occurrences: int
        Suggestions: string list
    }

    type FailurePattern = {
        FailureReason: string
        Frequency: int
        CommonCodePatterns: string list
        PreventionStrategies: string list
    }

    type FailurePrediction = {
        FailureProbability: float
        IdentifiedRisks: FailureRisk list
        RecommendedActions: string list
        HistoricalContext: FailurePattern list
    }

    type PreventionRecommendation = {
        Priority: string
        Recommendations: string list
        CodeReview: string
        Testing: string
    }

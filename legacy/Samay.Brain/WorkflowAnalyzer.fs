namespace Samay.Brain

open System
open System.Text.RegularExpressions
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.Database

module WorkflowAnalyzer =

    /// Calculate semantic similarity between two text strings
    let calculateSimilarity (text1: string) (text2: string) =
        let words1 = text1.ToLower().Split([|' '; '\n'; '\t'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let words2 = text2.ToLower().Split([|' '; '\n'; '\t'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let intersection = Set.intersect words1 words2
        let union = Set.union words1 words2
        if Set.isEmpty union then 0.0
        else float (Set.count intersection) / float (Set.count union)

    /// Extract key patterns from code
    let extractCodePatterns (code: string) =
        let patterns = [
            ("function_calls", Regex(@"\w+\(.*?\)", RegexOptions.IgnoreCase))
            ("variable_declarations", Regex(@"(let|var|const)\s+\w+", RegexOptions.IgnoreCase))
            ("control_structures", Regex(@"(if|for|while|switch|match)\s*\(", RegexOptions.IgnoreCase))
            ("error_handling", Regex(@"(try|catch|finally|with)", RegexOptions.IgnoreCase))
        ]
        patterns
        |> List.map (fun (name, regex) -> 
            let matches = regex.Matches(code)
            (name, matches.Count))

    /// Match workflows based on semantic similarity
    let matchWorkflows (config: AppConfig) (query: string) =
        let workflows = Database.getAllVerifiedWorkflows config
        workflows
        |> List.map (fun w -> 
            let similarity = calculateSimilarity query w.OriginalIssueDescription
            (w, similarity))
        |> List.filter (fun (_, sim) -> sim > 0.3)
        |> List.sortByDescending snd
        |> List.take (min 5 (List.length workflows))
        |> List.map fst

    /// Analyze workflow success patterns
    let analyzeSuccessPatterns (workflows: VerifiedWorkflow list) =
        workflows
        |> List.groupBy (fun w -> extractCodePatterns w.FinalCorrectCode)
        |> List.map (fun (patterns, group) -> 
            {
                Patterns = patterns
                SuccessCount = List.length group
                AverageComplexity = group |> List.averageBy (fun w -> float w.FinalCorrectCode.Length)
                CommonSolutions = group |> List.map (fun w -> w.FinalCorrectCode) |> List.distinct
            })

    /// Recommend solutions based on similar past workflows
    let recommendSolutions (config: AppConfig) (issueDescription: string) =
        let similarWorkflows = matchWorkflows config issueDescription
        similarWorkflows
        |> List.map (fun w -> {
            RecommendedSolution = w.FinalCorrectCode
            Confidence = calculateSimilarity issueDescription w.OriginalIssueDescription
            SourceWorkflow = w.SolvedIssueId
            Reasoning = $"Based on similar issue: {w.OriginalIssueTitle}"
        })



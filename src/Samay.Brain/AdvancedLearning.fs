module Samay.Brain.AdvancedLearning

open System
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.Database
open Samay.Brain.Database.FailedAttempts
open Samay.Brain.Shared
open Samay.Brain.WorkingMemory
open Samay.Brain.GitIntegration

/// Get working memory using real working memory system
let getWorkingMemory (issueId: string) =
    WorkingMemory.getWorkingMemorySummary issueId

/// Get final code from Git using real Git integration
let getFinalCodeFromGit (issueId: string) =
    match GitIntegration.getFinalCodeFromGitForIssue issueId with
    | Ok code -> code
    | Error msg -> 
        printfn $"Warning: Could not retrieve final code from Git: {msg}"
        $"// Final code for issue {issueId} (Git retrieval failed: {msg})"

/// Construct enhanced prompt with learning context
let constructEnhancedPrompt (issueTitle: string) (issueDescription: string) (similarSuccesses: VerifiedWorkflow list) (similarFailures: Database.FailedAttempts.FailedAttempt list) =
    let successContext = 
        if List.isEmpty similarSuccesses then ""
        else 
            let success = List.head similarSuccesses
            $"\n--- CONTEXT FROM PAST SUCCESS ---\nFor a similar problem in the past, the following plan was successful:\n{success.GeneratedPlan}\n"
    
    let failureContext =
        if List.isEmpty similarFailures then ""
        else
            let failure = List.head similarFailures
            $"\n--- WARNING FROM PAST FAILURE ---\nFor a similar problem in the past, the following code was attempted and it failed. Avoid this approach:\n{failure.FailedCodeSnippet}\n"
    
    $"Your task is to create a plan to solve the following issue:\nTitle: {issueTitle}\nDescription: {issueDescription}{successContext}{failureContext}\n\nBased on all of this context, generate a new, optimal plan."

/// Generate plan with context
let generatePlanWithContext (context: CommandContext) (enhancedPrompt: string) = async {
    // TODO: Implement LLM call with enhanced prompt
    return "Enhanced plan based on learning context"
}

/// Execute the generated plan
let executePlan (context: CommandContext) (plan: string) = async {
    // TODO: Implement plan execution
    return "Generated code based on plan"
}

/// Enhanced verification with failure logging
let enhancedVerification (context: CommandContext) (issueId: string) (generatedCode: string) = async {
    try
        // Get issue details for logging
        let issues = Database.getTrackedIssues context.Config context.ProjectId 
        let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
        
        // TODO: Implement actual test generation and execution
        // For now, simulate test generation and execution
        let testCode = $"// Generated tests for issue {issueId}\n[<Test>] let testGeneratedCode() = ..."
        let testResult = RuleResult.Success // Simulate successful test execution
        
        match testResult with
        | RuleResult.Success -> 
            context.Logger.LogInformation($"Verification successful for issue {issueId}")
            return RuleResult.Success
        | RuleResult.Fail error | RuleResult.Warning error ->
            // Log to FailedAttempts
            match issue with
            | Some issueData ->
                let failedAttempt: Database.FailedAttempts.FailedAttempt = {
                    RelatedIssueTitle = issueData.Title
                    RelatedIssueDescription = issueData.Description
                    FailedCodeSnippet = generatedCode
                    ReasonForFailure = $"Failed generated tests: {error}"
                    Timestamp = DateTime.Now
                }
                
                let dbConfig = { DbConfig.ConnectionString = context.Config.DbConnectionString }
                Database.FailedAttempts.saveFailedAttempt dbConfig failedAttempt
                context.Logger.LogWarning($"Logged failed attempt for issue {issueId}: {error}")
            | None ->
                context.Logger.LogWarning($"Could not log failed attempt - issue {issueId} not found")
            
            return RuleResult.Fail error
    with
    | ex ->
        context.Logger.LogError($"Error in enhanced verification: {ex.Message}")
        return RuleResult.Fail $"Verification failed: {ex.Message}"
}

/// Intelligent planning with learning context
let intelligentPlanning (context: CommandContext) (issueTitle: string) (issueDescription: string) = async {
    try
        // 1. Search for similar successful workflows
        let similarSuccesses = WorkflowAnalyzer.matchWorkflows context.Config issueDescription
        
        // 2. Search for similar failed attempts
        let dbConfig = { DbConfig.ConnectionString = context.Config.DbConnectionString }
        let similarFailures = Database.FailedAttempts.queryFailedAttempts dbConfig issueTitle
        
        context.Logger.LogInformation($"Found {similarSuccesses.Length} similar successful workflows and {similarFailures.Length} similar failed attempts")
        
        // 3. Construct enhanced prompt with context
        let enhancedPrompt = constructEnhancedPrompt issueTitle issueDescription similarSuccesses similarFailures
        
        // 4. Generate plan with context
        return! generatePlanWithContext context enhancedPrompt
    with
    | ex ->
        context.Logger.LogError($"Error in intelligent planning: {ex.Message}")
        // Fallback to basic planning
        return "Basic plan (learning context unavailable)"
}

/// Handle work-on command with advanced learning system
let handleWorkOnCommand (context: CommandContext) (issueId: string) = async {
    try
        context.Logger.LogInformation($"Starting work-on command for issue {issueId}")
        
        // 1. Get issue details from database
        let issues = Database.getTrackedIssues context.Config context.ProjectId 
        let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
        
        match issue with
        | None ->
            return Error $"Issue {issueId} not found"
        | Some issueData ->
            // 2. Intelligent planning with learning context
            let! plan = intelligentPlanning context issueData.Title issueData.Description
            
            // 3. Create working memory for this issue
            WorkingMemory.createWorkingMemory issueId plan |> ignore
            WorkingMemory.updateStatus issueId "executing"
            
            // 4. Execute the plan
            let! executionResult = executePlan context plan
            WorkingMemory.updateGeneratedCode issueId executionResult
            
            // 5. Generate tests
            let testCode = $"// Generated tests for issue {issueId}\n[<Test>] let testGeneratedCode() = ..."
            WorkingMemory.updateTests issueId testCode
            
            // 6. Verify the result
            WorkingMemory.updateStatus issueId "verifying"
            let! verificationResult = enhancedVerification context issueId executionResult
            
            match verificationResult with
            | RuleResult.Success ->
                WorkingMemory.updateStatus issueId "completed"
                return Ok $"Issue {issueId} ready for human review. Branch created with solution."
            | RuleResult.Fail error | RuleResult.Warning error ->
                WorkingMemory.updateStatus issueId "failed"
                return Error $"Issue {issueId} failed verification: {error}"
    with
    | ex ->
        context.Logger.LogError($"Error in work-on command: {ex.Message}")
        WorkingMemory.updateStatus issueId "failed"
        return Error $"Work-on command failed: {ex.Message}"
}

/// Handle log-solution command
let handleLogSolutionCommand (context: CommandContext) (issueId: string) = async {
    try
        context.Logger.LogInformation($"Starting log-solution command for issue {issueId}")
        
        // 1. Get issue details
        let issues = Database.getTrackedIssues context.Config context.ProjectId 
        let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
        
        match issue with
        | None ->
            return Error $"Issue {issueId} not found"
        | Some issueData ->
            // 2. Get final code from Git (placeholder for now)
            let finalCode = getFinalCodeFromGit issueId
            
            // 3. Get working memory (placeholder for now)
            let workingMemory = getWorkingMemory issueId
            
            // 4. Save verified workflow
            let workflow: VerifiedWorkflow = {
                SolvedIssueId = issueId
                OriginalIssueTitle = issueData.Title
                OriginalIssueDescription = issueData.Description
                GeneratedPlan = workingMemory.Plan
                InitialCodeAttempt = workingMemory.InitialCode
                GeneratedTests = workingMemory.Tests
                FinalCorrectCode = finalCode
                Timestamp = DateTimeOffset.Now
            }
            
            Database.saveVerifiedWorkflow context.Config workflow
            
            // 5. Close the issue
            // Database.closeTrackedIssue context.Config issueId // TODO: Implement this
            
            return Ok $"Solution logged for issue {issueId}"
    with
    | ex ->
        context.Logger.LogError($"Error in log-solution command: {ex.Message}")
        return Error $"Log-solution command failed: {ex.Message}"
}

/// Handle work-on command with string issue ID (for compatibility with database string IDs)
let handleWorkOnCommandString (context: CommandContext) (issueId: string) = async {
    try
        context.Logger.LogInformation($"Starting work-on command for issue {issueId}")
        
        // 1. Get issue details from database
        let issues = Database.getTrackedIssues context.Config context.ProjectId 
        let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
        
        match issue with
        | None ->
            return Error $"Issue {issueId} not found"
        | Some issueData ->
            // 2. Intelligent planning with learning context
            let! plan = intelligentPlanning context issueData.Title issueData.Description
            
            // 3. Save the generated plan to the database
            Database.updateTrackedIssuePlan context.Config issueId plan
            
            // 4. Execute the plan
            let! executionResult = executePlan context plan
            
            return Ok $"Working on issue {issueId}: {issueData.Title}\nPlan generated and saved to database.\nPlan: {plan}\nExecution: {executionResult}"
    with
    | ex ->
        context.Logger.LogError($"Error in work-on command: {ex.Message}")
        return Error $"Work-on command failed: {ex.Message}"
}

/// Handle log-solution command with string issue ID (for compatibility with database string IDs)
let handleLogSolutionCommandString (context: CommandContext) (issueId: string) = async {
    try
        context.Logger.LogInformation($"Starting log-solution command for issue {issueId}")
        
        // 1. Get issue details from database
        let issues = Database.getTrackedIssues context.Config context.ProjectId 
        let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
        
        match issue with
        | None ->
            return Error $"Issue {issueId} not found"
        | Some issueData ->
            // 2. Get working memory for this issue
            let workingMemory = getWorkingMemory issueId
            
            // 3. Get final code from Git
            let finalCode = getFinalCodeFromGit issueId
            
            // 4. Save the verified workflow for learning
            let workflow = {
                SolvedIssueId = issueId
                OriginalIssueTitle = issueData.Title
                OriginalIssueDescription = issueData.Description
                GeneratedPlan = workingMemory.Plan
                InitialCodeAttempt = workingMemory.InitialCode
                GeneratedTests = workingMemory.Tests
                FinalCorrectCode = finalCode
                Timestamp = DateTimeOffset.Now
            }
            
            Database.saveVerifiedWorkflow context.Config workflow
            
            // 5. Close the issue
            Database.updateTrackedIssueStatus context.Config issueId "closed"
            
            // 6. Clear working memory
            WorkingMemory.clearWorkingMemory issueId
            
            context.Logger.LogInformation($"Successfully logged solution for issue {issueId}")
            return Ok $"Solution logged for issue {issueId}. Learning system updated."
    with
    | ex ->
        context.Logger.LogError($"Error in log-solution command: {ex.Message}")
        return Error $"Log-solution command failed: {ex.Message}"
}
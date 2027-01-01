namespace Samay.Brain

open System
open System.Text.RegularExpressions
open System.IO
open System.Diagnostics
open System.Threading.Tasks
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.Database
open Samay.Brain.Shared
open Samay.Brain.LLMProvider

/// Advanced Learning System module
module AdvancedLearning =

    /// Helper to convert LLMError to string
    let llmErrorToString (err: LLMProvider.LLMError) =
        match err with
        | LLMProvider.InvalidConfiguration msg -> $"Invalid configuration: {msg}"
        | LLMProvider.RequestFailed msg -> $"Request failed: {msg}"
        | LLMProvider.ParseError msg -> $"Parse error: {msg}"
        | LLMProvider.ProviderError msg -> $"Provider error: {msg}"

    /// Calculate similarity between two strings using simple keyword matching
    let calculateSimilarity (text1: string) (text2: string) : float =
        if String.IsNullOrEmpty(text1) || String.IsNullOrEmpty(text2) then 0.0
        else
            let words1 = text1.ToLowerInvariant().Split([|' '; '.'; ','; ';'; '!'; '?'; '('; ')'; '['; ']'; '{'; '}'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
            let words2 = text2.ToLowerInvariant().Split([|' '; '.'; ','; ';'; '!'; '?'; '('; ')'; '['; ']'; '{'; '}'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
            
            let intersection = Set.intersect words1 words2 |> Set.count
            let union = Set.union words1 words2 |> Set.count
            
            if union = 0 then 0.0
            else float intersection / float union

    /// Search for similar successful workflows based on issue title and description
    let searchSimilarWorkflows (config: AppConfig) (issueTitle: string) (issueDescription: string) (maxResults: int) : VerifiedWorkflow list =
        try
            let allWorkflows = Database.getAllVerifiedWorkflows config
            
            let workflowsWithSimilarity = 
                allWorkflows
                |> List.map (fun workflow ->
                    let titleSimilarity = calculateSimilarity issueTitle workflow.OriginalIssueTitle
                    let descSimilarity = calculateSimilarity issueDescription workflow.OriginalIssueDescription
                    let avgSimilarity = (titleSimilarity + descSimilarity) / 2.0
                    workflow, avgSimilarity
                )
                |> List.filter (fun (_, similarity) -> similarity > 0.1) // Only include workflows with >10% similarity
                |> List.sortByDescending (fun (_, similarity) -> similarity)
                |> List.take maxResults
                |> List.map fst
            
            workflowsWithSimilarity
        with
        | ex ->
            printfn "Error searching similar workflows: %s" ex.Message
            []

    /// Search for similar failed attempts based on issue title and description
    let searchSimilarFailures (config: AppConfig) (issueTitle: string) (issueDescription: string) (maxResults: int) : FailedAttempt list =
        try
            let allFailedAttempts = Database.getAllFailedAttempts config
            
            let failuresWithSimilarity = 
                allFailedAttempts
                |> List.map (fun failedAttempt ->
                    let titleSimilarity = calculateSimilarity issueTitle failedAttempt.RelatedIssueTitle
                    let descSimilarity = calculateSimilarity issueDescription failedAttempt.RelatedIssueDescription
                    let avgSimilarity = (titleSimilarity + descSimilarity) / 2.0
                    failedAttempt, avgSimilarity
                )
                |> List.filter (fun (_, similarity) -> similarity > 0.1) // Only include failures with >10% similarity
                |> List.sortByDescending (fun (_, similarity) -> similarity)
                |> List.take maxResults
                |> List.map fst
            
            failuresWithSimilarity
        with
        | ex ->
            printfn "Error searching similar failures: %s" ex.Message
            []

    /// Get working memory from database
    let getWorkingMemory (config: AppConfig) (issueId: string) : WorkingMemory option =
        Database.getWorkingMemoryByIssueId config issueId

    /// Get final code from Git using git commands
    let getFinalCodeFromGit (issueId: string) : string =
        try
            let workingDir = Directory.GetCurrentDirectory()
            if not (GitIntegration.isGitRepository workingDir) then
                "[Not in a git repository]"
            else
                match GitIntegration.getFinalCodeFromGit workingDir issueId with
                | Ok code -> 
                    if String.IsNullOrWhiteSpace(code) then
                        "[No code found for this issue in Git history]"
                    else
                        code
                | Error msg -> 
                    sprintf "[Git error: %s]" msg
        with
        | ex -> 
            sprintf "[Git integration error: %s]" ex.Message

    /// Construct enhanced prompt with learning context
    let constructEnhancedPrompt (issueTitle: string) (issueDescription: string) (similarSuccesses: VerifiedWorkflow list) (similarFailures: FailedAttempt list) =
        let successContext = 
            if List.isEmpty similarSuccesses then ""
            else 
                let success = List.head similarSuccesses
                sprintf "\n--- CONTEXT FROM PAST SUCCESS ---\nFor a similar problem in the past, the following plan was successful:\n%s\n" success.GeneratedPlan
        
        let failureContext =
            if List.isEmpty similarFailures then ""
            else
                let failure = List.head similarFailures
                sprintf "\n--- WARNING FROM PAST FAILURE ---\nFor a similar problem in the past, the following code was attempted and it failed. Avoid this approach:\n%s\n" failure.FailedCodeSnippet
        
        sprintf "Your task is to create a plan to solve the following issue:\nTitle: %s\nDescription: %s%s%s\n\nBased on all of this context, generate a new, optimal plan." issueTitle issueDescription successContext failureContext

    /// Generate plan with context using LLM
    let generatePlanWithContext (context: CommandContext) (enhancedPrompt: string) = async {
        try
            let! result = context.LLMProvider.GetCompletionAsync(enhancedPrompt)
            match result with
            | Ok plan -> return plan
            | Error error -> return sprintf "Enhanced plan based on learning context (LLM error: %s)" (llmErrorToString error)
        with
        | ex -> return sprintf "Enhanced plan based on learning context (Exception: %s)" ex.Message
    }

    /// Execute the generated plan using LLM
    let executePlan (context: CommandContext) (plan: string) = async {
        try
            let systemPrompt = """You are an expert software engineer. Given a plan, generate the actual code implementation. 
Focus on:
1. Following the plan step by step
2. Writing clean, maintainable code
3. Including proper error handling
4. Adding appropriate comments
5. Following best practices for the target language

Return only the code implementation without explanations."""
            
            let userPrompt = sprintf "Please implement the following plan:\n\n%s" plan
            
            let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
            match result with
            | Ok code -> return code
            | Error error -> return sprintf "Generated code based on plan (LLM error: %s)" (llmErrorToString error)
        with
        | ex -> return sprintf "Generated code based on plan (Exception: %s)" ex.Message
    }

    /// Detect language from code content
    let private detectLanguage (code: string) : string =
        let codeLower = code.ToLowerInvariant()
        if codeLower.Contains("let ") && codeLower.Contains("->") then "fsharp"
        elif codeLower.Contains("def ") && codeLower.Contains(":") then "python"
        elif codeLower.Contains("function ") && codeLower.Contains("=>") then "javascript"
        elif codeLower.Contains("public class") && codeLower.Contains(";") then "csharp"
        else "fsharp" // Default to F#

    /// Get appropriate test runner and project type for language
    let private getTestRunner (language: string) : string * string =
        match language with
        | "fsharp" -> ("dotnet", "xunit -lang F#")
        | "csharp" -> ("dotnet", "xunit -lang C#")
        | "python" -> ("pytest", "")
        | "javascript" -> ("npm", "test")
        | _ -> ("dotnet", "xunit -lang F#") // Default

    /// Parse test output to extract meaningful error information
    let private parseTestOutput (stdOut: string) (stdErr: string) : string =
        let lines = stdOut.Split([|'\n'; '\r'|], StringSplitOptions.RemoveEmptyEntries)
        let errorLines = lines |> Array.filter (fun line -> 
            line.Contains("FAILED") || line.Contains("Error:") || line.Contains("Exception:"))
        
        if errorLines.Length > 0 then
            let summary = String.Join("\n", errorLines |> Array.take 5) // Take first 5 error lines
            sprintf "Test Failures:\n%s" summary
        else
            sprintf "Test execution failed. Exit code indicates failure.\nSTDOUT:\n%s\nSTDERR:\n%s" stdOut stdErr

    /// Log verification attempt to console (no DB record)
    let private logVerificationAttempt (config: AppConfig) (issueId: string) (generatedCode: string) (tests: string) (result: RuleResult) (executionTime: TimeSpan) =
        let resultStr = match result with | RuleResult.Success -> "Success" | RuleResult.Fail msg -> sprintf "Fail: %s" msg | RuleResult.Warning msg -> sprintf "Warning: %s" msg
        printfn "[Audit] Verification for issue %s: %s (time: %d ms)" issueId resultStr (int executionTime.TotalMilliseconds)

    /// Log failed verification attempt for future learning
    let private logFailedAttempt (config: AppConfig) (issueId: string) (generatedCode: string) (reason: string) =
        try
            let failedAttempt = {
                Id = 0 // Will be auto-generated by database
                RelatedIssueTitle = sprintf "Issue %s" issueId
                RelatedIssueDescription = sprintf "Failed verification for issue %s" issueId
                FailedCodeSnippet = generatedCode
                ReasonForFailure = Some reason
                Timestamp = DateTimeOffset.Now
            }
            
            Database.saveFailedAttempt config failedAttempt
            printfn "[Learning] Failed attempt logged for issue %s: %s" issueId reason
        with
        | ex -> printfn "[Learning] Failed to log failed attempt: %s" ex.Message

    /// Enhanced verification with failure logging
    let enhancedVerification (context: CommandContext) (issueId: string) (generatedCode: string) = async {
        let startTime = DateTime.Now
        try
            // Generate tests for the code using LLM
            let systemPrompt = """You are a testing expert. Generate comprehensive tests for the provided code.
Focus on:
1. Unit tests for all functions
2. Edge cases and error conditions
3. Integration tests where appropriate
4. Performance tests if relevant
5. Security tests if applicable

Return only the test code without explanations."""
            let userPrompt = sprintf "Please generate tests for this code:\n\n%s" generatedCode
            let! testResult = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
            match testResult with
            | Ok tests ->
                // --- Real test execution with language detection ---
                let language = detectLanguage generatedCode
                let (runner, projectType) = getTestRunner language
                // For now, only support F# - extend this for other languages later
                if language <> "fsharp" then
                    let result = RuleResult.Fail (sprintf "Language '%s' not yet supported for test execution" language)
                    let executionTime = DateTime.Now - startTime
                    logVerificationAttempt context.Config issueId generatedCode tests result executionTime
                    logFailedAttempt context.Config issueId generatedCode (sprintf "Language '%s' not supported" language)
                    return result
                else
                    let tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), sprintf "samay_verify_%s" (Guid.NewGuid().ToString("N")))
                    System.IO.Directory.CreateDirectory(tempDir) |> ignore
                    let codeFile = System.IO.Path.Combine(tempDir, "GeneratedCode.fs")
                    let testFile = System.IO.Path.Combine(tempDir, "GeneratedTests.fs")
                    // Resource limits: Check code and test size
                    if generatedCode.Length > 10000 || tests.Length > 10000 then
                        let result = RuleResult.Fail "Generated code or tests exceed size limits (10KB each)"
                        let executionTime = DateTime.Now - startTime
                        logVerificationAttempt context.Config issueId generatedCode tests result executionTime
                        logFailedAttempt context.Config issueId generatedCode "Code or tests exceed size limits"
                        return result
                    else
                        System.IO.File.WriteAllText(codeFile, generatedCode)
                        System.IO.File.WriteAllText(testFile, tests)
                        // Create a new xUnit F# project
                        let psiNew = new System.Diagnostics.ProcessStartInfo()
                        psiNew.FileName <- "dotnet"
                        psiNew.Arguments <- "new xunit -lang F#"
                        psiNew.WorkingDirectory <- tempDir
                        psiNew.RedirectStandardOutput <- true
                        psiNew.RedirectStandardError <- true
                        psiNew.UseShellExecute <- false
                        let procNew = System.Diagnostics.Process.Start(psiNew)
                        procNew.WaitForExit()
                        // Add code and test files to project
                        let projFile = System.IO.Directory.GetFiles(tempDir, "*.fsproj").[0]
                        let projText = System.IO.File.ReadAllText(projFile)
                        let newProjText = projText.Replace("<Compile Include=\"UnitTest1.fs\" />", "<Compile Include=\"GeneratedCode.fs\" />\n    <Compile Include=\"GeneratedTests.fs\" />")
                        System.IO.File.WriteAllText(projFile, newProjText)
                        // Run dotnet test with timeout
                        let psiTest = new System.Diagnostics.ProcessStartInfo()
                        psiTest.FileName <- "dotnet"
                        psiTest.Arguments <- "test --no-build --logger trx"
                        psiTest.WorkingDirectory <- tempDir
                        psiTest.RedirectStandardOutput <- true
                        psiTest.RedirectStandardError <- true
                        psiTest.UseShellExecute <- false
                        let procTest = System.Diagnostics.Process.Start(psiTest)
                        // Set timeout (30 seconds)
                        let timeoutTask = async {
                            do! Async.Sleep(30000)
                            if not procTest.HasExited then
                                procTest.Kill()
                                return "TIMEOUT"
                            else
                                return "COMPLETED"
                        }
                        let! timeoutResult = Async.StartChild(timeoutTask)
                        let stdOut = procTest.StandardOutput.ReadToEnd()
                        let stdErr = procTest.StandardError.ReadToEnd()
                        procTest.WaitForExit()
                        let! finalResult = timeoutResult
                        // Clean up temp dir
                        try System.IO.Directory.Delete(tempDir, true) with _ -> ()
                        // Parse result with better error reporting
                        let result =
                            match finalResult with
                            | "TIMEOUT" ->
                                let msg = sprintf "Test execution timed out for issue %s (30s limit)" issueId
                                printfn "[Verification] %s" msg
                                RuleResult.Fail msg
                            | "COMPLETED" ->
                                if procTest.ExitCode = 0 then
                                    printfn "[Verification] All tests passed for issue %s." issueId
                                    RuleResult.Success
                                else
                                    // Parse test output for better error reporting
                                    let errorSummary = parseTestOutput stdOut stdErr
                                    let msg = sprintf "Test run failed for issue %s.\n%s" issueId errorSummary
                                    printfn "[Verification] %s" msg
                                    RuleResult.Fail msg
                            | _ ->
                                RuleResult.Fail "Unexpected timeout result"
                        // Log the verification attempt
                        let executionTime = DateTime.Now - startTime
                        logVerificationAttempt context.Config issueId generatedCode tests result executionTime
                        // Log failed attempts for learning
                        match result with
                        | RuleResult.Fail reason ->
                            logFailedAttempt context.Config issueId generatedCode reason
                        | _ -> ()
                        return result
            | Error error ->
                let result = RuleResult.Fail (sprintf "Test generation failed: %s" (llmErrorToString error))
                let executionTime = DateTime.Now - startTime
                logVerificationAttempt context.Config issueId generatedCode "" result executionTime
                logFailedAttempt context.Config issueId generatedCode (sprintf "Test generation failed: %s" (llmErrorToString error))
                return result
        with
        | ex ->
            let result = RuleResult.Fail (sprintf "Verification failed: %s" ex.Message)
            let executionTime = DateTime.Now - startTime
            logVerificationAttempt context.Config issueId generatedCode "" result executionTime
            logFailedAttempt context.Config issueId generatedCode (sprintf "Verification exception: %s" ex.Message)
            return result
    }

    /// Intelligent planning with learning context
    let intelligentPlanning (context: CommandContext) (issueTitle: string) (issueDescription: string) = async {
        // 1. Search for similar successful workflows using real database queries
        let similarSuccesses = searchSimilarWorkflows context.Config issueTitle issueDescription 3
        
        // 2. Search for similar failed attempts using real database queries
        let similarFailures = searchSimilarFailures context.Config issueTitle issueDescription 2
        
        // 3. Construct enhanced prompt with context
        let enhancedPrompt = constructEnhancedPrompt issueTitle issueDescription similarSuccesses similarFailures
        
        // 4. Generate plan with context
        return! generatePlanWithContext context enhancedPrompt
    }

    /// Handle work-on command with advanced learning system
    let handleWorkOnCommand (context: CommandContext) (issueId: string) = async {
        try
            context.Logger.LogInformation(sprintf "Starting work-on command for issue %s" issueId)
            
            // 1. Get issue details from database
            let issues = Database.getTrackedIssues context.Config context.ProjectId 
            let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
            
            match issue with
            | None ->
                return Error (sprintf "Issue %s not found" issueId)
            | Some issueData ->
                // 2. Intelligent planning with learning context
                let! plan = intelligentPlanning context issueData.Title issueData.Description
                
                // 3. Execute the plan
                let! executionResult = executePlan context plan

                // Generate tests for the code using LLM for working memory
                let systemPromptTests = """You are a testing expert. Generate comprehensive tests for the provided code.
Focus on:
1. Unit tests for all functions
2. Edge cases and error conditions
3. Integration tests where appropriate
4. Performance tests if relevant
5. Security tests if applicable

Return only the test code without explanations."""
            
                let userPromptTests = sprintf "Please generate tests for this code:\n\n%s" executionResult
                let! testResult = context.LLMProvider.GetCompletionAsync(systemPromptTests, userPromptTests)
                let generatedTests = match testResult with Ok t -> t | Error _ -> ""

                // Save working memory
                let workingMemory = {
                    IssueId = issueId
                    Plan = plan
                    InitialCode = executionResult
                    Tests = generatedTests
                    Timestamp = DateTimeOffset.Now
                }
                Database.saveWorkingMemory context.Config workingMemory
                
                // 4. Verify the result
                let! verificationResult = enhancedVerification context issueId executionResult
                
                match verificationResult with
                | RuleResult.Success ->
                    return Ok (sprintf "Issue %s ready for human review" issueId)
                | RuleResult.Fail error | RuleResult.Warning error ->
                    return Error (sprintf "Issue %s failed verification: %s" issueId error)
        with
        | ex ->
            context.Logger.LogError(sprintf "Error in work-on command: %s" ex.Message)
            return Error (sprintf "Work-on command failed: %s" ex.Message)
    }

    /// Handle log-solution command
    let handleLogSolutionCommand (context: CommandContext) (issueId: string) = async {
        try
            context.Logger.LogInformation(sprintf "Starting log-solution command for issue %s" issueId)
            
            // 1. Get issue details
            let issues = Database.getTrackedIssues context.Config context.ProjectId 
            let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
            
            match issue with
            | None ->
                return Error (sprintf "Issue %s not found" issueId)
            | Some issueData ->
                // 2. Get final code from Git using GitIntegration
                let finalCode = getFinalCodeFromGit issueId
                
                // 3. Get working memory
                let workingMemoryOption = getWorkingMemory context.Config issueId
                
                match workingMemoryOption with
                | Some workingMemory ->
                    // 4. Save verified workflow
                    let workflow: VerifiedWorkflow = {
                        Id = 0 // Will be auto-generated by database
                        SolvedIssueId = issueId
                        OriginalIssueTitle = issueData.Title
                        OriginalIssueDescription = issueData.Description
                        GeneratedPlan = workingMemory.Plan
                        InitialCodeAttempt = workingMemory.InitialCode
                        GeneratedTests = workingMemory.Tests
                        FinalCorrectCode = finalCode
                        Plan = workingMemory.Plan // for backward compatibility
                        InitialCode = workingMemory.InitialCode // for backward compatibility
                        Tests = workingMemory.Tests // for backward compatibility
                        Timestamp = DateTimeOffset.Now
                    }
                    
                    Database.saveVerifiedWorkflow context.Config workflow
                    
                    // 5. Close the issue
                    Database.updateTrackedIssueStatus context.Config issueId "closed"
                    
                    return Ok (sprintf "Solution logged for issue %s" issueId)
                | None ->
                    return Error (sprintf "Working memory not found for issue %s" issueId)
        with
        | ex ->
            context.Logger.LogError(sprintf "Error in log-solution command: %s" ex.Message)
            return Error (sprintf "Log-solution command failed: %s" ex.Message)
    } 

    /// Handle work-on command with string issue ID (for compatibility with database string IDs)
    let handleWorkOnCommandString (context: CommandContext) (issueId: string) = async {
        try
            context.Logger.LogInformation(sprintf "Starting work-on command for issue %s" issueId)
            
            // 1. Get issue details from database
            let issues = Database.getTrackedIssues context.Config context.ProjectId 
            let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
            
            match issue with
            | None ->
                return Error (sprintf "Issue %s not found" issueId)
            | Some issueData ->
                // 2. Intelligent planning with learning context
                let! plan = intelligentPlanning context issueData.Title issueData.Description
                
                // 3. Execute the plan
                let! executionResult = executePlan context plan
                
                return Ok (sprintf "Working on issue %s: %s\nPlan: %s\nExecution: %s" issueId issueData.Title plan executionResult)
        with
        | ex ->
            context.Logger.LogError(sprintf "Error in work-on command: %s" ex.Message)
            return Error (sprintf "Work-on command failed: %s" ex.Message)
    }

    /// Handle log-solution command with string issue ID (for compatibility with database string IDs)
    let handleLogSolutionCommandString (context: CommandContext) (issueId: string) = async {
        try
            context.Logger.LogInformation(sprintf "Starting log-solution command for issue %s" issueId)
            
            // 1. Get issue details from database
            let issues = Database.getTrackedIssues context.Config context.ProjectId 
            let issue = issues |> List.tryFind (fun i -> i.Id = issueId)
            
            match issue with
            | None ->
                return Error (sprintf "Issue %s not found" issueId)
            | Some issueData ->
                // 2. Generate final solution using learning patterns
                let workingMemoryOption = getWorkingMemory context.Config issueId
                
                match workingMemoryOption with
                | Some workingMemory ->
                    let! finalCode = async { return getFinalCodeFromGit issueId }
                    
                    // 3. Save the verified workflow for learning
                    let workflow = {
                        Id = 0 // Will be auto-generated by database
                        SolvedIssueId = issueId  // Use string ID directly
                        OriginalIssueTitle = issueData.Title
                        OriginalIssueDescription = issueData.Description
                        GeneratedPlan = workingMemory.Plan
                        InitialCodeAttempt = workingMemory.InitialCode
                        GeneratedTests = workingMemory.Tests
                        FinalCorrectCode = finalCode
                        Plan = workingMemory.Plan // for backward compatibility
                        InitialCode = workingMemory.InitialCode // for backward compatibility
                        Tests = workingMemory.Tests // for backward compatibility
                        Timestamp = DateTimeOffset.Now
                    }
                    
                    Database.saveVerifiedWorkflow context.Config workflow
                    
                    // 4. Close the issue
                    Database.updateTrackedIssueStatus context.Config issueId "closed"
                    
                    return Ok (sprintf "Solution logged for issue %s" issueId)
                | None ->
                    return Error (sprintf "Working memory not found for issue %s" issueId)
        with
        | ex ->
            context.Logger.LogError(sprintf "Error in log-solution command: %s" ex.Message)
            return Error (sprintf "Log-solution command failed: %s" ex.Message)

// Close the AdvancedLearning module
}
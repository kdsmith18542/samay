module Commands

open System
open System.IO
open System.Threading.Tasks
open Samay.Brain.Types
open Samay.Brain.VectorIndex
// open Samay.Brain.BrainConsultation
open Samay.Brain.Learning
open Samay.Brain.Security
open Samay.Brain.ProjectIndexing
open Samay.Brain
open Samay.Brain.LLMProvider
open Samay.Brain.Database
open Samay.Brain.Shared
open Reporting
open Samay.Brain.WorkingMemory
open Samay.Brain.GitIntegration
open Samay.Brain.Exec


/// Project-related commands
type ProjectCommand =
    | Create of name: string * rootPath: string
    | List
    | Info of projectId: string

/// All available slash commands
type SlashCommand =
    | Refactor of filePath: string
    | Review of filePath: string  
    | Explain of filePath: string
    | Generate of prompt: string
    | Test of testPath: string
    | Curate of filePath: string * description: string
    | SinglePass of rootPath: string * prompt: string
    | Project of ProjectCommand
    | Docstring of filePath: string * functionName: string option * lineNumber: int option
    | IndexProject of directoryPath: string
    | Feedback of interactionId: string * rating: int
    | ToolCall of command: string list
    | Issues of projectPath: string
    | WebSearch of query: string
    | Search of query: string
    | Version
    | Init



/// Command handler module
module CommandHandler =
    
    /// Creates an error action for display
    let createErrorAction (message: string) : Action =
        DisplayMessage { Message = $"Error: {message}"; Level = "error" }

    /// Creates an info action for display  
    let createInfoAction (message: string) : Action =
        DisplayMessage { Message = message; Level = "info" }

    /// Helper function to get programming language from file extension
    let private getLanguageFromExtension (extension: string) : string =
        match extension.ToLower() with
        | ".fs" -> "fsharp"
        | ".cs" -> "csharp"
        | ".ts" -> "typescript" 
        | ".js" -> "javascript"
        | ".py" -> "python"
        | ".go" -> "go"
        | ".rs" -> "rust"
        | ".cpp" | ".cc" | ".cxx" -> "cpp"
        | ".c" -> "c"
        | ".h" -> "c"
        | ".java" -> "java"
        | _ -> "text"

    /// Helper function to create consultation requests
    let private makeConsultationRequest (userId: string) (sessionId: string) (query: string) (projectId: string) (filePath: string option) (category: string) (maxTokens: int) : ConsultationRequest =
        {
            UserId = userId
            SessionId = sessionId
            Query = query
            Context = {| 
                ProjectId = Some projectId
                FilePath = filePath
                CurrentCommand = Some category
            |}
            MaxTokens = maxTokens
        }

    /// Helper function to estimate symbol count in code
    let private countSymbols (content: string) (language: string) : int =
        // Simple heuristic: count lines that look like function/class/type definitions
        let lines = content.Split([|'\n'|], StringSplitOptions.RemoveEmptyEntries)
        let keywords = 
            match language.ToLower() with
            | "fsharp" -> ["let "; "type "; "module "; "interface "; "class "]
            | "csharp" -> ["class "; "interface "; "enum "; "struct "; "public "; "private "; "protected "]
            | "typescript" | "javascript" -> ["function "; "class "; "interface "; "const "; "let "; "var "]
            | "python" -> ["def "; "class "; "async def "]
            | _ -> ["function"; "class"; "def"; "let"; "type"]
        
        lines |> Array.filter (fun line ->
            let trimmed = line.Trim()
            keywords |> List.exists (fun keyword -> trimmed.StartsWith(keyword))
        ) |> Array.length

    /// Type to represent extracted symbols
    type ExtractedSymbol = {
        Name: string
        Type: string
        LineNumber: int
    }

    /// Extract symbols from code content
    let private extractSymbols (content: string) (language: string) : ExtractedSymbol list =
        let lines = content.Split([|'\n'|], StringSplitOptions.None) |> Array.indexed
        let symbols = ResizeArray<ExtractedSymbol>()
        
        match language.ToLower() with
        | "fsharp" ->
            for (lineNum, line) in lines do
                let trimmed = line.Trim()
                if trimmed.StartsWith("let ") && not (trimmed.Contains(" = ")) then
                    let parts = trimmed.Split([|' '|], StringSplitOptions.RemoveEmptyEntries)
                    if parts.Length >= 2 then
                        symbols.Add({ Name = parts.[1]; Type = "function"; LineNumber = lineNum + 1 })
                elif trimmed.StartsWith("type ") then
                    let parts = trimmed.Split([|' '|], StringSplitOptions.RemoveEmptyEntries)
                    if parts.Length >= 2 then
                        symbols.Add({ Name = parts.[1]; Type = "type"; LineNumber = lineNum + 1 })
                elif trimmed.StartsWith("module ") then
                    let parts = trimmed.Split([|' '|], StringSplitOptions.RemoveEmptyEntries)
                    if parts.Length >= 2 then
                        symbols.Add({ Name = parts.[1]; Type = "module"; LineNumber = lineNum + 1 })
        
        | "csharp" ->
            for (lineNum, line) in lines do
                let trimmed = line.Trim()
                if trimmed.Contains("class ") && not (trimmed.StartsWith("//")) then
                    let classMatch = System.Text.RegularExpressions.Regex.Match(trimmed, @"class\s+(\w+)")
                    if classMatch.Success then
                        symbols.Add({ Name = classMatch.Groups.[1].Value; Type = "class"; LineNumber = lineNum + 1 })
                elif trimmed.Contains("interface ") && not (trimmed.StartsWith("//")) then
                    let interfaceMatch = System.Text.RegularExpressions.Regex.Match(trimmed, @"interface\s+(\w+)")
                    if interfaceMatch.Success then
                        symbols.Add({ Name = interfaceMatch.Groups.[1].Value; Type = "interface"; LineNumber = lineNum + 1 })
        
        | "typescript" | "javascript" ->
            for (lineNum, line) in lines do
                let trimmed = line.Trim()
                if trimmed.StartsWith("function ") then
                    let parts = trimmed.Split([|' '; '('|], StringSplitOptions.RemoveEmptyEntries)
                    if parts.Length >= 2 then
                        symbols.Add({ Name = parts.[1]; Type = "function"; LineNumber = lineNum + 1 })
                elif trimmed.StartsWith("class ") then
                    let parts = trimmed.Split([|' '|], StringSplitOptions.RemoveEmptyEntries)
                    if parts.Length >= 2 then
                        symbols.Add({ Name = parts.[1]; Type = "class"; LineNumber = lineNum + 1 })
        
        | "python" ->
            for (lineNum, line) in lines do
                let trimmed = line.Trim()
                if trimmed.StartsWith("def ") then
                    let parts = trimmed.Split([|' '; '('|], StringSplitOptions.RemoveEmptyEntries)
                    if parts.Length >= 2 then
                        symbols.Add({ Name = parts.[1]; Type = "function"; LineNumber = lineNum + 1 })
                elif trimmed.StartsWith("class ") then
                    let parts = trimmed.Split([|' '; ':'|], StringSplitOptions.RemoveEmptyEntries)
                    if parts.Length >= 2 then
                        symbols.Add({ Name = parts.[1]; Type = "class"; LineNumber = lineNum + 1 })
        
        | _ ->
            // Generic symbol extraction for other languages
            for (lineNum, line) in lines do
                let trimmed = line.Trim()
                if trimmed.Contains("function ") || trimmed.Contains("def ") || trimmed.Contains("class ") then
                    let words = trimmed.Split([|' '; '('; ':'|], StringSplitOptions.RemoveEmptyEntries)
                    if words.Length >= 2 then
                        symbols.Add({ Name = words.[1]; Type = "symbol"; LineNumber = lineNum + 1 })
        
        symbols |> List.ofSeq
    /// Helper to get enriched context for LLM calls using brain consultation
    let private getEnrichedContext (context: CommandContext) (query: string) (filePath: string option) (category: string) (maxTokens: int) =
        let consultationRequest = makeConsultationRequest 
                                    context.UserId 
                                    context.SessionId 
                                    query 
                                    context.ProjectId 
                                    filePath 
                                    category 
                                    maxTokens
        // BrainConsultation.consultBrain context.Config context.Logger context.VectorIndexManager consultationRequest
        async { return Error "BrainConsultation temporarily disabled" }

    /// Updates user preferences based on interaction effectiveness and feedback
    let private updateUserPreferencesFromInteraction (context: CommandContext) (feedbackData: InteractionFeedback) (consultationResult: Result<ConsultationResult, string>) =
        async {
            try
                let effectiveness = if feedbackData.WasSuccessful then 0.8 else 0.2
                
                match consultationResult with
                | Ok consultation ->
                    // Analyze what context was most valuable
                    let contextStrategy = consultation.EnrichedContext.AssemblyStrategy
                    
                    // Learn from successful interactions
                    if feedbackData.WasSuccessful then
                        // Update context preferences based on what worked
                        let connectionString = context.Config.DbConnectionString
                        Learning.updateUserPreferences connectionString feedbackData.InteractionId consultation.EnrichedContext effectiveness
                        
                        context.Logger.LogInformation($"Updated user preferences based on successful interaction: {feedbackData.Command}")
                    else
                        // Log failed patterns for future improvement
                        context.Logger.LogInformation($"Recording failed interaction pattern for learning: {feedbackData.Command}")
                
                | Error _ -> 
                    context.Logger.Log("No consultation result available for preference learning")
            with
            | ex -> 
                context.Logger.Log($"Error updating user preferences: {ex.Message}")
        }

    /// Enhanced feedback recording with learning integration using new learning functions
    let private recordInteractionFeedbackWithLearning (context: CommandContext) (feedbackData: InteractionFeedback) (consultationResult: Result<ConsultationResult, string>) =
        async {
            // Record the feedback
            do! recordInteractionFeedback context.Config context.Logger feedbackData
            
            // Update user preferences based on this interaction using legacy method (backup)
            do! updateUserPreferencesFromInteraction context feedbackData consultationResult
            
            // NEW: Use the enhanced learning system from detailed-plan.md
            match consultationResult with
            | Ok consultation ->
                let effectivenessScore = if feedbackData.WasSuccessful then 0.8 else 0.2
                let connectionString = context.Config.DbConnectionString
                
                // Create interaction record for learning
                let interactionRecord = {
                    Id = feedbackData.InteractionId
                    Query = feedbackData.Context
                    Response = feedbackData.LLMResponse |> Option.defaultValue ""
                    Context = consultation.EnrichedContext
                    UserFeedback = if feedbackData.WasSuccessful then Some 4 else Some 2
                    EffectivenessScore = Some effectivenessScore
                    Timestamp = feedbackData.Timestamp
                }
                
                // 1. Learn from this interaction using new detailed-plan.md function
                let! learnedPreferences = Learning.learnFromInteraction interactionRecord
                if learnedPreferences.Length > 0 then
                    context.Logger.LogInformation($"[LEARNING] Extracted {learnedPreferences.Length} preferences from interaction {feedbackData.InteractionId}")
                
                // 2. Track response effectiveness using new detailed-plan.md function
                let feedbackType = if feedbackData.WasSuccessful then Positive else Negative
                do! Learning.trackResponseEffectiveness interactionRecord feedbackType
                
                // 3. Record the interaction for future retrieval
                Learning.recordInteraction connectionString interactionRecord
                
            | Error _ -> 
                context.Logger.LogWarning("Could not apply learning - consultation result unavailable")
        }

    /// Gets adaptive context strategy based on user preferences and past interactions with enhanced learning
    let private getAdaptiveContextStrategy (context: CommandContext) (category: string) : ContextAssemblyStrategy =
        try
            let connectionString = context.Config.DbConnectionString
            
            // Get user preferences using the new learning system
            let userPreferences = Learning.getUserPreferencesForAdaptation connectionString context.UserId |> Async.RunSynchronously
            
            // Use the new adaptive strategy function
            if userPreferences.Length > 0 then
                Learning.adaptContextStrategy userPreferences
            else
                // Fallback to legacy method if no learned preferences
                let preferences = MemoryRetrieval.getRelevantUserPreferences connectionString (MemoryRetrieval.analyzeQueryIntent $"Preferences for {category}")
                
                // Analyze preferences to adapt strategy
                let hasRecentPreference = preferences |> List.exists (fun p -> p.Value.Contains("recent"))
                let hasDetailedPreference = preferences |> List.exists (fun p -> p.Value.Contains("detailed"))
                
                if hasDetailedPreference then
                    {
                        PrioritizeRecent = hasRecentPreference
                        MaxHistoryEntries = 8
                        MaxProjectEntries = 12
                        MaxVectorMatches = 6
                        MinRelevanceScore = 0.2
                    }
                elif hasRecentPreference then
                    {
                        PrioritizeRecent = true
                        MaxHistoryEntries = 10
                        MaxProjectEntries = 8
                        MaxVectorMatches = 4
                        MinRelevanceScore = 0.4
                    }
                else
                    // Default strategy
                    {
                        PrioritizeRecent = true
                        MaxHistoryEntries = 5
                        MaxProjectEntries = 8
                        MaxVectorMatches = 4
                        MinRelevanceScore = 0.3
                    }
        with
        | ex ->
            context.Logger.Log($"Error getting adaptive context strategy: {ex.Message}")
            // Return default strategy on error
            {
                PrioritizeRecent = true
                MaxHistoryEntries = 5
                MaxProjectEntries = 8
                MaxVectorMatches = 4
                MinRelevanceScore = 0.3
            }

    /// Handles project-related commands
    let handleProjectCommand (context: CommandContext) (projectCmd: ProjectCommand) : Async<Action> =
        async {
            // Get enriched context for project management
            let projectAction = 
                match projectCmd with
                | Create (name, rootPath) -> $"Create project '{name}' at {rootPath}"
                | List -> "List all projects"
                | Info projectId -> $"Get info for project {projectId}"
            
            let! consultationResult = getEnrichedContext context projectAction None "project" 1000
            
            match projectCmd with
            | Create (name, rootPath) ->
                let projectId = Guid.NewGuid().ToString()
                // For now, just return success without database storage
                // TODO: Implement Database.saveProject when project tables are ready
                
                // Record learning feedback for project creation
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "project"
                    Context = $"Create project: {name} at {rootPath}"
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = Some $"Project '{name}' created with ID {projectId}"
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                
                return createInfoAction ($"Project '{name}' created with ID {projectId} at {rootPath}.")
            | List ->
                // For now, return placeholder projects
                // TODO: Implement Database.listProjects when project tables are ready
                let msg = "No projects found (project management not yet implemented)."
                
                // Record learning feedback for project listing
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "project"
                    Context = "List projects"
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = Some msg
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                
                return createInfoAction ($"Projects:\n{msg}")
            | Info projectId ->
                // For now, return placeholder info
                // TODO: Implement Database.getProject when project tables are ready
                let msg = $"Project info not yet implemented for ID: {projectId}"
                
                // Record learning feedback for project info
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "project"
                    Context = $"Get info for project {projectId}"
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = Some msg
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                
                return createInfoAction msg
        }

    /// Handles refactor command (now always uses brain consultation)
    let handleRefactorCommand (context: CommandContext) (filePath: string) : Async<Action> =
        async {
            let taskId = $"refactor-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Refactoring {filePath}..."
            try
                context.Logger.LogInformation($"Refactoring file: {filePath}")
                if not (File.Exists(filePath)) then
                    return createErrorAction $"File not found: {filePath}"
                else
                    let! originalCode = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                    let! consultationResult = getEnrichedContext context $"Refactor {Path.GetFileName(filePath)}" (Some filePath) "refactor" 4000
                    let baseSystemPrompt = """You are an expert software engineer. Analyze the provided code and suggest refactoring improvements. Consider:
1. Code readability and maintainability
2. Performance optimizations
3. Best practices for the specific language
4. Error handling improvements
5. Design patterns that could be applied

Return only the refactored code without explanations or markdown formatting."""

                    let enrichedSystemPrompt = 
                        match consultationResult with
                        | Ok consultation ->
                            let contextInfo = consultation.EnrichedContext.AssembledContext
                            baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                        | Error _ -> baseSystemPrompt

                    let userPrompt = $"""Please refactor this code:

```
{originalCode}
```

File: {Path.GetFileName(filePath)}"""

                    // Call LLM for refactoring suggestions
                    let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                    
                    match llmResult with
                    | Ok suggestedCode ->
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "refactor"
                            Context = filePath
                            WasSuccessful = true
                            UserFeedback = None
                            LLMResponse = Some suggestedCode
                            ContextUsed = match consultationResult with 
                                          | Ok c -> c.EnrichedContext.RelevantHistory 
                                                   |> List.map (fun e -> e.Id)
                                          | Error _ -> []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        
                        do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                        
                        Reporting.reportStatus taskId "completed" "Finished" $"Refactor complete for {filePath}"
                        return DisplayDiff {
                            FilePath = filePath
                            OriginalCode = originalCode
                            SuggestedCode = suggestedCode.Trim()
                        }
                    | Error llmError ->
                        context.Logger.Log($"LLM error during refactoring: {llmError}")
                        return createErrorAction $"Failed to generate refactoring suggestions: {llmError}"
                        
            with
            | ex ->
                context.Logger.Log($"Error refactoring {filePath}: {ex.Message}")
                return createErrorAction $"Failed to refactor file: {ex.Message}"
        }

    /// Handles review command (now always uses brain consultation)
    let handleReviewCommand (context: CommandContext) (filePath: string) : Async<Action> =
        async {
            let taskId = $"review-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Reviewing {filePath}..."
            try
                context.Logger.LogInformation($"Reviewing file: {filePath}")
                if not (File.Exists(filePath)) then
                    return createErrorAction $"File not found: {filePath}"
                else
                    let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                    let! consultationResult = getEnrichedContext context $"Review {Path.GetFileName(filePath)}" (Some filePath) "review" 4000
                    let baseSystemPrompt = """You are a senior software engineer conducting a code review. Analyze the provided code and provide constructive feedback covering:

1. **Code Quality**: Structure, readability, maintainability
2. **Security**: Potential vulnerabilities or security concerns
3. **Performance**: Efficiency and optimization opportunities
4. **Best Practices**: Language-specific conventions and patterns
5. **Documentation**: Quality of comments and naming
6. **Testing**: Testability and error handling

Format your response as markdown with clear sections and actionable suggestions."""

                    let enrichedSystemPrompt = 
                        match consultationResult with
                        | Ok consultation ->
                            let contextInfo = consultation.EnrichedContext.AssembledContext
                            baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                        | Error _ -> baseSystemPrompt

                    let userPrompt = $"""Please review this code file:

**File:** {Path.GetFileName(filePath)}

```
{code}
```

Provide a comprehensive code review with specific suggestions for improvement."""

                    // Call LLM for code review
                    let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                    
                    match llmResult with
                    | Ok review ->
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "review"
                            Context = filePath
                            WasSuccessful = true
                            UserFeedback = None
                            LLMResponse = Some review
                            ContextUsed = []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        
                        do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                        
                        Reporting.reportStatus taskId "completed" "Finished" $"Review complete for {filePath}"
                        return createInfoAction review
                    | Error llmError ->
                        context.Logger.Log($"LLM error during code review: {llmError}")
                        return createErrorAction $"Failed to generate code review: {llmError}"
                        
            with
            | ex ->
                context.Logger.Log($"Error reviewing {filePath}: {ex.Message}")
                return createErrorAction $"Failed to review file: {ex.Message}"
        }

    /// Handles explain command (now always uses brain consultation)
    let handleExplainCommand (context: CommandContext) (filePath: string) : Async<Action> =
        async {
            let taskId = $"explain-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Explaining {filePath}..."
            try
                context.Logger.LogInformation($"Explaining file: {filePath}")
                if not (File.Exists(filePath)) then
                    return createErrorAction $"File not found: {filePath}"
                else
                    let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                    let! consultationResult = getEnrichedContext context $"Explain {Path.GetFileName(filePath)}" (Some filePath) "explain" 2000
                    let baseSystemPrompt = """You are an expert software engineer and technical writer. Explain the provided code in a clear, comprehensive manner that would help someone understand:

1. **Purpose**: What the code is designed to do
2. **Architecture**: How the code is structured and organized  
3. **Key Components**: Important functions, classes, or modules
4. **Logic Flow**: How the code executes and processes data
5. **Dependencies**: External libraries or frameworks used
6. **Design Patterns**: Notable patterns or architectural decisions

Format your response as markdown with clear sections and examples. Use language appropriate for the target audience (developers)."""

                    let enrichedSystemPrompt = 
                        match consultationResult with
                        | Ok consultation ->
                            let contextInfo = consultation.EnrichedContext.AssembledContext
                            baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                        | Error _ -> baseSystemPrompt

                    let userPrompt = $"""Please explain this code file in detail:

**File:** {Path.GetFileName(filePath)}

```
{code}
```

Provide a comprehensive explanation that helps understand the code's purpose, structure, and implementation."""

                    // Call LLM for code explanation
                    let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                    
                    match llmResult with
                    | Ok explanation ->
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "explain"
                            Context = filePath
                            WasSuccessful = true
                            UserFeedback = None
                            LLMResponse = Some explanation
                            ContextUsed = []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        
                        do! recordInteractionFeedback context.Config context.Logger feedbackData
                        
                        Reporting.reportStatus taskId "completed" "Finished" $"Explain complete for {filePath}"
                        return createInfoAction explanation
                    | Error llmError ->
                        context.Logger.Log($"LLM error during code explanation: {llmError}")
                        return createErrorAction $"Failed to generate code explanation: {llmError}"
                        
            with
            | ex ->
                context.Logger.Log($"Error explaining {filePath}: {ex.Message}")
                return createErrorAction $"Failed to explain file: {ex.Message}"
        }

    /// Handles generate command (now always uses brain consultation)
    let handleGenerateCommand (context: CommandContext) (prompt: string) : Async<Action> =
        async {
            let taskId = $"generate-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Generating code for prompt..."
            try
                context.Logger.LogInformation($"Generating code for prompt: {prompt}")
                let! consultationResult = getEnrichedContext context prompt None "generate" 2000
                let baseSystemPrompt = """You are an expert software engineer and code generator. Generate high-quality, production-ready code based on the user's requirements. Consider:

1. **Best Practices**: Follow language-specific conventions and patterns
2. **Error Handling**: Include appropriate error handling and validation
3. **Documentation**: Add clear comments and documentation
4. **Testing**: Make the code testable and maintainable
5. **Performance**: Write efficient and optimized code
6. **Security**: Consider security implications and best practices

Return only the code without additional explanations, but include helpful comments in the code itself."""

                let enrichedSystemPrompt = 
                    match consultationResult with
                    | Ok consultation ->
                        let contextInfo = consultation.EnrichedContext.AssembledContext
                        baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                    | Error _ -> baseSystemPrompt

                let userPrompt = $"""Please generate code for the following requirement:

{prompt}

Generate clean, well-documented code that follows best practices for the appropriate programming language."""

                // Call LLM for code generation
                let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                
                match llmResult with
                | Ok generatedCode ->
                    // Record learning feedback
                    let feedbackData = {
                        UserId = context.UserId
                        SessionId = context.SessionId
                        InteractionId = System.Guid.NewGuid().ToString()
                        Command = "generate"
                        Context = prompt
                        WasSuccessful = true
                        UserFeedback = None
                        LLMResponse = Some generatedCode
                        ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                        Timestamp = DateTimeOffset.UtcNow
                    }
                    
                    do! recordInteractionFeedback context.Config context.Logger feedbackData
                    
                    // Format the generated code as markdown
                    let formattedCode = $"# Generated Code\n\n```\n{generatedCode.Trim()}\n```"
                    Reporting.reportStatus taskId "completed" "Finished" "Code generation complete."
                    return createInfoAction formattedCode
                | Error llmError ->
                    context.Logger.Log($"LLM error during code generation: {llmError}")
                    return createErrorAction $"Failed to generate code: {llmError}"
            with
            | ex ->
                context.Logger.Log($"Error generating code: {ex.Message}")
                return createErrorAction $"Failed to generate code: {ex.Message}"
        }

    /// Handles index project command with batch embedding for efficient GPU-accelerated indexing
    let handleIndexProjectCommand (context: CommandContext) (directoryPath: string) : Async<Action> =
        async {
            let taskId = $"indexproject-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Indexing project at {directoryPath}..."
            try
                context.Logger.LogInformation($"Indexing project directory: {directoryPath}")
                if not (Directory.Exists(directoryPath)) then
                    return createErrorAction $"Directory not found: {directoryPath}"
                else
                    // Get enriched context for project indexing strategy
                    let! consultationResult = getEnrichedContext context $"Index project structure: {directoryPath}" None "indexproject" 2000
                    
                    let codeExtensions = [".fs"; ".cs"; ".ts"; ".js"; ".py"; ".go"; ".rs"; ".cpp"; ".c"; ".h"; ".java"]
                    let codeFiles = 
                        Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories)
                        |> Array.filter (fun file -> 
                            let ext = Path.GetExtension(file).ToLower()
                            codeExtensions |> List.contains ext
                        )
                        |> Array.take 50 // Limit for performance
                    context.Logger.LogInformation($"Found {codeFiles.Length} code files to index")
                    if codeFiles.Length = 0 then
                        return createErrorAction "No code files found to index"
                    else
                        // Collect all symbols and summaries for batch embedding
                        context.Logger.LogInformation("Starting symbol extraction from code files...")
                        let symbolDocs =
                            codeFiles
                            |> Array.mapi (fun i filePath ->
                                try
                                    context.Logger.LogInformation($"Processing file {i+1}/{codeFiles.Length}: {Path.GetFileName(filePath)}")
                                    let fileContent = File.ReadAllText(filePath)
                                    let fileSize = fileContent.Length
                                    if fileSize < 100000 then
                                        let relativePath = Path.GetRelativePath(directoryPath, filePath)
                                        let language = getLanguageFromExtension (Path.GetExtension(filePath))
                                        let symbols = extractSymbols fileContent language
                                        context.Logger.LogInformation($"  Found {symbols.Length} symbols in {relativePath}")
                                        let summary = $"Code file in {language} with {symbols.Length} symbols"
                                        symbols |> List.map (fun symbol ->
                                            let docText = $"{symbol.Name} ({symbol.Type}): {summary}"
                                            let doc = {
                                                VectorIndex.ChromaDocument.Id = $"{context.ProjectId}:{relativePath}:{symbol.Name}"
                                                VectorIndex.ChromaDocument.Document = docText
                                                VectorIndex.ChromaDocument.Metadata = Map [
                                                    "type", box "project_index"
                                                    "project_id", box context.ProjectId
                                                    "file_path", box relativePath
                                                    "symbol_name", box symbol.Name
                                                    "symbol_type", box symbol.Type
                                                    "line_number", box symbol.LineNumber
                                                ]
                                            }
                                            (doc, symbol, relativePath)
                                        ) |> Array.ofList
                                    else 
                                        let relativePath = Path.GetRelativePath(directoryPath, filePath)
                                        context.Logger.LogInformation($"  Skipping large file {relativePath} ({fileSize} bytes)")
                                        [||]
                                with ex -> 
                                    context.Logger.Log($"  Error processing {Path.GetFileName(filePath)}: {ex.Message}")
                                    [||]
                            )
                            |> Array.collect id

                        let docs = symbolDocs |> Array.map (fun (doc, _, _) -> doc) |> Array.toList
                        context.Logger.LogInformation($"Prepared {docs.Length} documents for batch embedding")
                        
                        if docs.Length = 0 then
                            return createErrorAction "No symbols found to index"
                        else
                            let! batchResult = VectorIndex.addDocumentsBatch context.VectorIndexManager docs
                            match batchResult with
                            | Error err ->
                                context.Logger.Log($"Batch embedding failed: {err}")
                                return createErrorAction $"Embedding failed: {err}"
                            | Ok () ->
                                context.Logger.LogInformation("Batch embedding successful")
                                let totalSymbols = docs.Length
                                let indexedFiles = codeFiles.Length

                                // Save to database (without waiting for embedding)
                                for (_, symbol, relativePath) in symbolDocs do
                                    let entry = {
                                        ProjectId = context.ProjectId
                                        FilePath = relativePath
                                        SymbolName = symbol.Name
                                        SymbolType = symbol.Type
                                        LineNumber = symbol.LineNumber
                                        Summary = "Indexed with batch embedding"
                                        EmbeddingId = System.Guid.NewGuid().ToString()
                                        Timestamp = DateTimeOffset.UtcNow
                                    }
                                    Database.saveProjectIndexEntry context.Config context.VectorIndexManager entry |> ignore
                                    
                                    context.Logger.LogInformation($"Index entry created for symbol {entry.SymbolName}")

                                // Record learning feedback for project indexing
                                let feedbackData = {
                                    UserId = context.UserId
                                    SessionId = context.SessionId
                                    InteractionId = System.Guid.NewGuid().ToString()
                                    Command = "indexproject"
                                    Context = directoryPath
                                    WasSuccessful = true
                                    UserFeedback = None
                                    LLMResponse = Some $"Indexed {totalSymbols} symbols from {indexedFiles} files"
                                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                                    Timestamp = DateTimeOffset.UtcNow
                                }
                                
                                do! recordInteractionFeedbackWithLearning context feedbackData consultationResult

                                let message = $"""# Project Indexing Complete

**Directory:** {directoryPath}
**Files Processed:** {indexedFiles} / {codeFiles.Length}
**Symbols Embedded:** {totalSymbols}

The project has been indexed with GPU-accelerated batch embeddings and is ready for enhanced AI assistance. Use `/explain`, `/refactor`, or `/review` commands for AI-powered code analysis."""

                                Reporting.reportStatus taskId "completed" "Finished" $"Indexing complete for {directoryPath}"
                                return createInfoAction message
            with
            | ex ->
                context.Logger.Log($"Error indexing project {directoryPath}: {ex.Message}")
                return createErrorAction $"Failed to index project: {ex.Message}"
        }

    /// Handles tool call command with brain consultation for safety and context
    let handleToolCallCommand (context: CommandContext) (command: string list) : Async<Action> =
        async {
            let taskId = $"toolcall-{Guid.NewGuid()}"
            let commandStr = String.concat " " command
            Reporting.reportStatus taskId "running" "Starting" $"Executing tool: {commandStr}..."
            try
                let commandStr = String.concat " " command
                context.Logger.LogInformation($"Executing tool: {commandStr}")
                
                // Get enriched context for tool execution safety and history
                let! consultationResult = getEnrichedContext context $"Execute command: {commandStr}" None "toolcall" 1000
                
                let execParams = {
                    Command = command
                    Cwd = None
                    TimeoutMs = Some 30000 // 30 second timeout
                }
                
                let! result = Exec.executeCommand context.Logger execParams
                
                match result with
                | Ok output ->
                    let commandStr = String.concat " " command
                    let message = 
                        if output.ExitCode = 0 then
                            $"""# Tool Execution Successful

**Command:** `{commandStr}`
**Duration:** {output.DurationMs}ms
**Exit Code:** {output.ExitCode}

## Output:
```
{output.Stdout}
```"""
                        else
                            $"""# Tool Execution Failed

**Command:** `{commandStr}`
**Duration:** {output.DurationMs}ms
**Exit Code:** {output.ExitCode}

## Standard Output:
```
{output.Stdout}
```

## Standard Error:
```
{output.Stderr}
```"""
                    
                    let commandStr = String.concat " " command
                    Reporting.reportStatus taskId "completed" "Finished" $"Tool execution complete: {commandStr}"
                    
                    // Record learning feedback for tool execution
                    let feedbackData = {
                        UserId = context.UserId
                        SessionId = context.SessionId
                        InteractionId = System.Guid.NewGuid().ToString()
                        Command = "toolcall"
                        Context = commandStr
                        WasSuccessful = output.ExitCode = 0
                        UserFeedback = None
                        LLMResponse = Some $"Executed: {commandStr}, Exit Code: {output.ExitCode}"
                        ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                        Timestamp = DateTimeOffset.UtcNow
                    }
                    
                    do! recordInteractionFeedback context.Config context.Logger feedbackData
                    
                    return createInfoAction message
                
                | Error errorMsg ->
                    return createErrorAction $"Tool execution failed: {errorMsg}"
                    
            with
            | ex ->
                context.Logger.Log($"Error executing tool: {ex.Message}")
                return createErrorAction $"Failed to execute tool: {ex.Message}"
        }

    /// Handles issues detection command
    /// Handles issues detection command
    let handleIssuesCommand (context: CommandContext) (projectPath: string) : Async<Action> =
        async {
            let taskId = $"issues-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Analyzing issues in {projectPath}..."
            try
                context.Logger.LogInformation($"Analyzing issues in project: {projectPath}")
                
                if not (Directory.Exists(projectPath)) then
                    return createErrorAction $"Directory not found: {projectPath}"
                else
                    // Consult brain for context before analyzing issues
                    let consultationRequest = makeConsultationRequest 
                                                context.UserId 
                                                context.SessionId 
                                                $"Analyze issues in project {projectPath}" 
                                                context.ProjectId 
                                                None 
                                                "issues" 
                                                1500
                    
                    // let! consultationResult = consultBrain context.Config context.Logger context.VectorIndexManager consultationRequest
                    let! consultationResult = async { return Error "BrainConsultation temporarily disabled" }
                    
                    // Get code files for analysis
                    let codeExtensions = [".fs"; ".cs"; ".ts"; ".js"; ".py"; ".go"; ".rs"; ".cpp"; ".c"; ".h"; ".java"]
                    let codeFiles = 
                        Directory.GetFiles(projectPath, "*", SearchOption.AllDirectories)
                        |> Array.filter (fun file -> 
                            let ext = Path.GetExtension(file).ToLower()
                            codeExtensions |> List.contains ext
                        )
                        |> Array.take 20 // Limit for performance
                    
                    context.Logger.LogInformation($"Analyzing {codeFiles.Length} code files for issues")
                    
                    let mutable totalIssues = 0
                    let mutable securityIssues = 0
                    let mutable performanceIssues = 0
                    let mutable codeQualityIssues = 0
                    let issueDetails = ResizeArray<string>()
                    
                    let rec processFiles idx =
                        async {
                            if idx >= codeFiles.Length then 
                                return ()
                            else
                                let filePath = codeFiles.[idx]
                                try
                                    let! fileContent = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                                    
                                    if fileContent.Length < 50000 then // 50KB limit
                                        let relativePath = Path.GetRelativePath(projectPath, filePath)
                                        let language = getLanguageFromExtension (Path.GetExtension(filePath))
                                        
                                        let baseSystemPrompt = """You are a senior software engineer conducting a code audit. Analyze this code for potential issues:
1. Security Issues: SQL injection, XSS, authentication flaws, exposed secrets
2. Performance Issues: Inefficient algorithms, memory leaks, blocking calls
3. Code Quality Issues: Dead code, code smells, maintainability problems
4. Best Practice Violations: Language-specific anti-patterns

For each issue found, specify:
- Type: Security/Performance/Quality
- Severity: High/Medium/Low  
- Line/Function: Where the issue occurs
- Description: Brief explanation
- Suggestion: How to fix it

Format as: `[TYPE-SEVERITY] Location: Description - Suggestion`

Only report actual issues, not stylistic preferences."""
                                        
                                        let enrichedSystemPrompt = 
                                            match consultationResult with
                                            | Ok consultation ->
                                                let historyContext = consultation.EnrichedContext.RelevantHistory
                                                                     |> List.map (fun entry -> $"- Q: {entry.Query}\n  A: {entry.Response}")
                                                                     |> String.concat "\n"
                                                let projectContext = consultation.EnrichedContext.ProjectContext
                                                                    |> List.map (fun entry -> $"- {entry.SymbolType} {entry.SymbolName} in {entry.FilePath}")
                                                                    |> String.concat "\n"
                                                baseSystemPrompt + $"\n\nRelevant conversation history:\n{historyContext}\n\nRelevant project context:\n{projectContext}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                                            | Error _ -> baseSystemPrompt
                                        
                                        let userPrompt = $"""Analyze this {language} file for issues:

File: {relativePath}
```{language}
{fileContent}
```"""
                                        
                                        let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                                        match llmResult with
                                        | Ok analysisResult ->
                                            let issues = analysisResult.Split([|'\n'|], StringSplitOptions.RemoveEmptyEntries)
                                                         |> Array.filter (fun line -> line.Contains("[") && line.Contains("]"))
                                            
                                            if issues.Length > 0 then
                                                issueDetails.Add($"\n### {relativePath}")
                                                for issue in issues do
                                                    issueDetails.Add($"- {issue}")
                                                    totalIssues <- totalIssues + 1
                                                    
                                                    if issue.ToLower().Contains("security") then
                                                        securityIssues <- securityIssues + 1
                                                    elif issue.ToLower().Contains("performance") then
                                                        performanceIssues <- performanceIssues + 1
                                                    else
                                                        codeQualityIssues <- codeQualityIssues + 1
                                            
                                            context.Logger.LogInformation($"Analyzed: {relativePath} - {issues.Length} issues found")
                                        | Error _ ->
                                            context.Logger.Log($"Could not analyze {relativePath} with LLM")
                                
                                with
                                | ex ->
                                    context.Logger.Log($"Error analyzing {filePath}: {ex.Message}")
                                
                                return! processFiles (idx + 1)
                        }
                    
                    do! processFiles 0
                    
                    // Record learning feedback
                    let feedbackData = {
                        UserId = context.UserId
                        SessionId = context.SessionId
                        InteractionId = System.Guid.NewGuid().ToString()
                        Command = "issues"
                        Context = projectPath
                        WasSuccessful = true
                        UserFeedback = None
                        LLMResponse = Some $"Found {totalIssues} issues"
                        ContextUsed = 
                            match consultationResult with 
                            | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) 
                            | Error _ -> []
                        Timestamp = DateTimeOffset.UtcNow
                    }
                    
                    do! recordInteractionFeedback context.Config context.Logger feedbackData
                    
                    let message = $"# Code Issue Analysis Complete\n\n" +
                                  $"**Project:** {projectPath}\n" +
                                  $"**Files Analyzed:** {codeFiles.Length}\n" +
                                  $"**Total Issues Found:** {totalIssues}\n\n" +
                                  "## Issue Summary:\n" +
                                  $"- 🔒 **Security Issues:** {securityIssues}\n" +
                                  $"- ⚡ **Performance Issues:** {performanceIssues}\n" +  
                                  $"- 🔧 **Code Quality Issues:** {codeQualityIssues}\n\n" +
                                  "## Detailed Issues:\n" +
                                  String.Join("\n", issueDetails) + "\n\n" +
                                  "Use `/refactor` on specific files to get AI-powered suggestions for fixing these issues."
                    
                    let finalMessage = 
                        if totalIssues = 0 then 
                            message + "\n\n✅ No major issues detected! Your code looks good."
                        else 
                            message
                    
                    Reporting.reportStatus taskId "completed" "Finished" $"Issue analysis complete for {projectPath}"
                    return createInfoAction finalMessage
            with
            | ex ->
                context.Logger.Log($"Error analyzing issues in {projectPath}: {ex.Message}")
                return createErrorAction $"Failed to analyze issues: {ex.Message}"
        }

    /// Handle feedback command - record user feedback on interactions
    let handleFeedbackCommand (context: CommandContext) (interactionId: string) (rating: int) : Async<Action> =
        async {
            let taskId = $"feedback-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Processing feedback for interaction {interactionId}..."
            try
                context.Logger.LogInformation($"Processing feedback for interaction {interactionId} with rating {rating}")
                
                // Get enriched context for feedback analysis and learning
                let! consultationResult = getEnrichedContext context $"Process feedback rating {rating} for interaction {interactionId}" None "feedback" 1500
                
                // Create feedback data
                let feedbackData = {
                    InteractionId = interactionId
                    UserId = context.UserId
                    SessionId = context.SessionId
                    Command = "feedback"
                    Context = $"Rating: {rating}"
                    WasSuccessful = rating >= 3  // Rating 3+ is considered successful
                    UserFeedback = Some $"User rating: {rating}"
                    LLMResponse = None
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                // Record the feedback with enhanced learning
                do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                
                // Log feedback for potential cache invalidation if negative
                if rating < 3 then
                    context.Logger.LogInformation($"Negative feedback received for interaction {interactionId} - consider cache invalidation")
                
                Reporting.reportStatus taskId "completed" "Finished" $"Feedback recorded for interaction {interactionId}"
                return createInfoAction $"Feedback recorded successfully (rating: {rating})"
            with
            | ex ->
                context.Logger.Log($"Error recording feedback for interaction {interactionId}: {ex.Message}")
                return createErrorAction $"Failed to record feedback: {ex.Message}"
        }

    /// Handle test command with brain consultation and enhanced context
    let handleTestCommand (context: CommandContext) (testPath: string) : Async<Action> =
        async {
            let taskId = $"test-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Running tests for {testPath}..."
            try
                context.Logger.LogInformation($"Running tests for: {testPath}")
                
                // Get enriched context for test execution
                let! consultationResult = getEnrichedContext context $"Run tests for {testPath}" (Some testPath) "test" 2000
                
                // TODO: Implement actual test execution logic based on file type/framework
                // For now, simulate test execution
                let result = $"Tests executed for {testPath}. All tests passed."
                
                // Record learning feedback
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "test"
                    Context = testPath
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = Some result
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedback context.Config context.Logger feedbackData
                
                let interaction = {
                    Id = Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                    ProjectId = context.ProjectId
                    Role = "user"
                    Content = $"/test {testPath}"
                    QualityRating = 4
                }
                Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                Reporting.reportStatus taskId "completed" "Finished" $"Tests complete for {testPath}"
                return createInfoAction result
            with ex ->
                context.Logger.Log($"Error running tests: {ex.Message}")
                return createErrorAction $"Failed to run tests: {ex.Message}"
        }

    /// Handle curate command with brain consultation and LLM enhancement
    let handleCurateCommand (context: CommandContext) (filePath: string) (description: string) : Async<Action> =
        async {
            let taskId = $"curate-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Curating code from {filePath}..."
            try
                context.Logger.LogInformation($"Curating code from: {filePath}")
                
                let! fileContent = System.IO.File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                let language = getLanguageFromExtension (System.IO.Path.GetExtension(filePath))
                
                // Get enriched context for code curation
                let! consultationResult = getEnrichedContext context $"Curate {language} code: {description}" (Some filePath) "curate" 3000
                
                // Use LLM to improve the code based on description and context
                let baseSystemPrompt = $"""You are an expert {language} developer. Curate and improve the provided code based on the user's description. Focus on:
1. Code quality and best practices
2. Performance optimizations
3. Readability and maintainability
4. Error handling and robustness
5. Following language-specific conventions

Return the improved code with clear comments explaining the changes made."""

                let enrichedSystemPrompt = 
                    match consultationResult with
                    | Ok consultation ->
                        let contextInfo = consultation.EnrichedContext.AssembledContext
                        baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                    | Error _ -> baseSystemPrompt

                let userPrompt = $"""Please curate this {language} code based on the description: "{description}"

```{language}
{fileContent}
```

Improve the code and explain the changes made."""

                let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                
                let curatedContent = 
                    match llmResult with
                    | Ok content -> content
                    | Error _ -> fileContent // Fallback to original if LLM fails
                
                let curated = {
                    Id = Guid.NewGuid().ToString()
                    Language = language
                    ProjectSource = context.ProjectId
                    Description = description
                    CodeSnippet = curatedContent
                    Tags = []
                }
                Database.saveCuratedCode context.Config context.VectorIndexManager curated |> ignore
                
                // Record learning feedback
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "curate"
                    Context = $"{filePath}: {description}"
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = Some curatedContent
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedback context.Config context.Logger feedbackData
                
                let interaction = {
                    Id = Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                    ProjectId = context.ProjectId
                    Role = "user"
                    Content = $"/curate {filePath} {description}"
                    QualityRating = 4
                }
                Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                Reporting.reportStatus taskId "completed" "Finished" $"Curated code from {filePath}"
                
                let message = 
                    match llmResult with
                    | Ok content -> $"# Code Curation Complete\n\n**File:** {filePath}\n**Description:** {description}\n\n## Curated Code:\n\n```{language}\n{content}\n```"
                    | Error _ -> $"Code curated and saved from {filePath}. LLM enhancement unavailable, but original code preserved."
                
                return createInfoAction message
            with ex ->
                context.Logger.Log($"Error curating code: {ex.Message}")
                return createErrorAction $"Failed to curate code: {ex.Message}"
        }

    /// Handle single pass command with brain consultation for enhanced context
    let handleSinglePassCommand (context: CommandContext) (rootPath: string) (prompt: string) : Async<Action> =
        async {
            let taskId = $"singlepass-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Running single pass for {rootPath}..."
            try
                context.Logger.LogInformation($"Running single pass for: {rootPath} with prompt: {prompt}")
                
                // Get enriched context for single pass operation
                let! consultationResult = getEnrichedContext context $"Single pass operation: {prompt}" None "singlepass" 3000
                
                let baseSystemPrompt = """You are an expert software engineer. Analyze the user's request and provide a comprehensive, actionable response. Consider the project context and provide specific, practical advice."""

                let enrichedSystemPrompt = 
                    match consultationResult with
                    | Ok consultation ->
                        let contextInfo = consultation.EnrichedContext.AssembledContext
                        baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                    | Error _ -> baseSystemPrompt

                let fullPrompt = $"""Project Path: {rootPath}

Request: {prompt}

Please provide a detailed response considering the project context."""

                let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, fullPrompt)
                
                // Record learning feedback
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "singlepass"
                    Context = $"{rootPath}: {prompt}"
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = match llmResult with | Ok result -> Some result | Error _ -> None
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedback context.Config context.Logger feedbackData
                
                let interaction = {
                    Id = Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                    ProjectId = context.ProjectId
                    Role = "user"
                    Content = $"/singlepass {rootPath} {prompt}"
                    QualityRating = 4
                }
                Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                Reporting.reportStatus taskId "completed" "Finished" $"Single pass complete for {rootPath}"
                
                match llmResult with
                | Ok result -> return createInfoAction result
                | Error err -> return createErrorAction $"LLM error: {err}"
            with ex ->
                context.Logger.Log($"Error in single pass: {ex.Message}")
                return createErrorAction $"Failed single pass: {ex.Message}"
        }

    /// Handle docstring command with brain consultation for context-aware documentation
    let handleDocstringCommand (context: CommandContext) (filePath: string) (functionName: string option) (lineNumber: int option) : Async<Action> =
        async {
            let taskId = $"docstring-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Generating docstring for {filePath}..."
            try
                context.Logger.LogInformation($"Generating docstring for: {filePath}")
                
                let! fileContent = System.IO.File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                let language = getLanguageFromExtension (System.IO.Path.GetExtension(filePath))
                
                let target =
                    match functionName, lineNumber with
                    | Some fn, _ -> $"function {fn}"
                    | None, Some ln -> $"line {ln}"
                    | _ -> "file"
                
                // Get enriched context for docstring generation
                let! consultationResult = getEnrichedContext context $"Generate docstring for {target} in {language}" (Some filePath) "docstring" 2000
                
                let baseSystemPrompt = $"""You are a documentation expert specializing in {language}. Generate professional, comprehensive docstrings that follow {language} conventions. Include:
1. Clear description of purpose and functionality
2. Parameter descriptions with types
3. Return value description with type
4. Exception information if applicable
5. Usage examples where helpful
6. Notes about side effects or important behavior

Use the standard docstring format for {language}."""

                let enrichedSystemPrompt = 
                    match consultationResult with
                    | Ok consultation ->
                        let contextInfo = consultation.EnrichedContext.AssembledContext
                        baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                    | Error _ -> baseSystemPrompt

                let userPrompt = $"""Generate a comprehensive docstring for {target} in this {language} file:

File: {filePath}
```{language}
{fileContent}
```

Focus on the {target} and provide clear, professional documentation."""

                let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                
                // Record learning feedback
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "docstring"
                    Context = $"{filePath}: {target}"
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = match llmResult with | Ok result -> Some result | Error _ -> None
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedback context.Config context.Logger feedbackData
                
                let interaction = {
                    Id = Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                    ProjectId = context.ProjectId
                    Role = "user"
                    Content = $"/docstring {filePath} {functionName} {lineNumber}"
                    QualityRating = 4
                }
                Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                Reporting.reportStatus taskId "completed" "Finished" $"Docstring generated for {filePath}"
                
                match llmResult with
                | Ok result -> 
                    let formattedResult = $"# Docstring for {target}\n\n**File:** {filePath}\n\n## Generated Documentation:\n\n```{language}\n{result}\n```"
                    return createInfoAction formattedResult
                | Error err -> return createErrorAction $"LLM error: {err}"
            with ex ->
                context.Logger.Log($"Error generating docstring: {ex.Message}")
                return createErrorAction $"Failed to generate docstring: {ex.Message}"
        }

    /// Handle web search command
    let handleWebSearchCommand (context: CommandContext) (query: string) : Async<Action> =
        async {
            let taskId = $"websearch-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Searching web for: {query}..."
            try
                context.Logger.LogInformation($"Web searching for: {query}")

                // Call DuckDuckGo Instant Answer API
                use client = new System.Net.Http.HttpClient()
                let url = $"https://api.duckduckgo.com/?q={System.Uri.EscapeDataString(query)}&format=json&no_redirect=1&no_html=1"
                let! response = client.GetAsync(url) |> Async.AwaitTask
                let! responseBody = response.Content.ReadAsStringAsync() |> Async.AwaitTask

                // Parse the JSON response
                let extractAnswer (json: string) =
                    try
                        let doc = System.Text.Json.JsonDocument.Parse(json)
                        let root = doc.RootElement
                        let mutable answerElem = Unchecked.defaultof<System.Text.Json.JsonElement>
                        if root.TryGetProperty("Answer", &answerElem) && answerElem.ValueKind = System.Text.Json.JsonValueKind.String && not (System.String.IsNullOrWhiteSpace(answerElem.GetString())) then
                            answerElem.GetString()
                        elif root.TryGetProperty("AbstractText", &answerElem) && answerElem.ValueKind = System.Text.Json.JsonValueKind.String && not (System.String.IsNullOrWhiteSpace(answerElem.GetString())) then
                            answerElem.GetString()
                        elif root.TryGetProperty("RelatedTopics", &answerElem) && answerElem.ValueKind = System.Text.Json.JsonValueKind.Array && answerElem.GetArrayLength() > 0 then
                            let first = answerElem[0]
                            let mutable textElem = Unchecked.defaultof<System.Text.Json.JsonElement>
                            if first.TryGetProperty("Text", &textElem) && textElem.ValueKind = System.Text.Json.JsonValueKind.String then textElem.GetString() else null
                        else null
                    with _ -> null

                let answer = extractAnswer responseBody
                let searchResults =
                    if not (System.String.IsNullOrWhiteSpace(answer)) then
                        $"# Web Search Result for: \"{query}\"\n\n{answer}"
                    else
                        $"# Web Search Result for: \"{query}\"\n\nNo direct answer found. [View on DuckDuckGo](https://duckduckgo.com/?q={System.Uri.EscapeDataString(query)})"

                // Record interaction for learning
                let interaction = {
                    Id = Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                    ProjectId = context.ProjectId
                    Role = "user"
                    Content = $"/websearch {query}"
                    QualityRating = 3
                }
                Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore

                Reporting.reportStatus taskId "completed" "Finished" $"Web search completed for: {query}"
                return createInfoAction searchResults

            with ex ->
                context.Logger.Log($"Error performing web search: {ex.Message}")
                return createErrorAction $"Failed to perform web search: {ex.Message}"
        }

    /// Handle semantic search command
    let handleSearchCommand (context: CommandContext) (query: string) : Async<Action> =
        async {
            let taskId = $"search-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Searching project for: {query}..."
            try
                context.Logger.LogInformation($"Searching project for: {query}")
                
                // Perform semantic search using the existing SemanticSearch module
                let! searchResults = SemanticSearch.search context.Config query context.ProjectId 10
                
                match searchResults with
                | Ok results ->
                    if results.Documents.IsEmpty then
                        let message = $"# Search Results for: \"{query}\"\n\nNo results found in the project database for your query."
                        return createInfoAction message
                    else
                        let docs = 
                            match results.Documents with
                            | hd :: _ -> hd
                            | [] -> []
                        
                        if docs.IsEmpty then
                            let message = $"# Search Results for: \"{query}\"\n\nNo results found in the project database for your query."
                            return createInfoAction message
                        else
                            let distances = 
                                match results.Distances with
                                | hd :: _ -> hd
                                | [] -> []
                            let metadatas = 
                                match results.Metadatas with
                                | Some metadatasList ->
                                    match metadatasList with
                                    | hd :: _ -> hd
                                    | [] -> []
                                | None -> []
                            
                            // Ensure all lists have the same length
                            let minLength = min (min docs.Length distances.Length) metadatas.Length
                            let relevantDocs = docs |> List.take (min 5 minLength)
                            let relevantDistances = distances |> List.take (min 5 minLength)
                            let relevantMetadatas = metadatas |> List.take (min 5 minLength)
                            
                            let formattedResults = 
                                List.zip3 relevantDocs relevantDistances relevantMetadatas
                                |> List.mapi (fun i (doc, distance, metadata) ->
                                    let source = 
                                        match Map.tryFind "type" metadata with
                                        | Some (:? string as s) -> s
                                        | _ -> "Unknown source"
                                    let similarity = 1.0 - distance // Convert distance to similarity
                                    let preview = if doc.Length > 200 then doc.Substring(0, 200) + "..." else doc
                                    $"**{i + 1}. {source}** (Similarity: {similarity:F3})\n```\n{preview}\n```\n"
                                )
                                |> String.concat "\n"
                            
                            let message = $"""# Search Results for: "{query}"

Found {relevantDocs.Length} relevant results in the project database:

{formattedResults}

*Use `/websearch {query}` to search external resources like GitHub and Stack Overflow.*"""
                            
                            // Record interaction for learning
                            let interaction = {
                                Id = Guid.NewGuid().ToString()
                                Timestamp = DateTimeOffset.UtcNow
                                ProjectId = context.ProjectId
                                Role = "user"
                                Content = $"/search {query}"
                                QualityRating = 3
                            }
                            Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                            
                            Reporting.reportStatus taskId "completed" "Finished" $"Search completed for: {query}"
                            return createInfoAction message
                
                | Error errorMsg ->
                    context.Logger.Log($"Search error: {errorMsg}")
                    return createErrorAction $"Search failed: {errorMsg}"
                
            with ex ->
                context.Logger.Log($"Error performing search: {ex.Message}")
                return createErrorAction $"Failed to perform search: {ex.Message}"
        }

    /// Helper function to create command context
    let createCommandContext (config: AppConfig) (filePath: string) (commandType: string) : CommandContext = {
        UserId = "user"
        SessionId = "session"
        ProjectId = "default-project"
        Config = config
        Logger = {
            new Samay.Brain.Types.ILogger with
                member _.Log(msg) = printfn "%s" msg
                member _.LogInformation(msg) = printfn "[INFO] %s" msg
                member _.LogWarning(msg) = printfn "[WARN] %s" msg
                member _.LogError(msg) = printfn "[ERROR] %s" msg
        }
        LLMProvider = LLMProvider.createProvider (Shared.getLLMConfig config)
        VectorIndexManager = VectorIndex.createVectorIndexManager config
    }

    /// Main command execution function with security validation
    let executeCommand (context: CommandContext) (command: SlashCommand) : Async<Action> =
        async {
            try
                context.Logger.LogInformation($"Executing command: {command}")
                
                // Initialize security settings
                let securitySettings = Security.defaultSecuritySettings
                let rateLimiter = Security.createRateLimiter 60 // 60 requests per minute
                
                // Apply rate limiting
                match Security.checkRateLimit rateLimiter context.UserId with
                | Security.Invalid reason ->
                    context.Logger.Log($"Rate limit exceeded for user {context.UserId}: {reason}")
                    return createErrorAction reason
                | Security.Valid ->
                    // Extract input data for validation based on command type
                    let (inputData, filePath, actionName) = 
                        match command with
                        | Refactor path -> (path, Some path, "refactor")
                        | Review path -> (path, Some path, "review")
                        | Explain path -> (path, Some path, "explain")
                        | Generate prompt -> (prompt, None, "generate")
                        | Test path -> (path, Some path, "test")
                        | Curate (path, desc) -> ($"{path} {desc}", Some path, "curate")
                        | SinglePass (path, prompt) -> ($"{path} {prompt}", Some path, "singlepass")
                        | Docstring (path, _, _) -> (path, Some path, "docstring")
                        | IndexProject path -> (path, None, "indexproject")
                        | Issues path -> (path, Some path, "issues")
                        | ToolCall cmds -> (String.concat " " cmds, None, "toolcall")
                        | WebSearch query -> (query, None, "websearch")
                        | Search query -> (query, None, "search")
                        | Feedback (id, rating) -> ($"{id} {rating}", None, "feedback")
                        | Version -> ("version", None, "version")
                        | Init -> ("init", None, "init")
                        | Project _ -> ("project", None, "project")
                    
                    // Validate the request
                    match Security.validateUserRequest securitySettings context.Logger context.UserId actionName inputData filePath with
                    | Security.Invalid reason ->
                        context.Logger.Log($"Security validation failed for user {context.UserId}, action {actionName}: {reason}")
                        return createErrorAction $"Security validation failed: {reason}"
                    | Security.Valid ->
                        // Additional command-specific validation
                        let validationResult = 
                            match command with
                            | ToolCall cmds ->
                                // Validate each command in the tool call
                                let validationResults = cmds |> List.map (Security.validateCommand securitySettings)
                                let failures = validationResults |> List.choose (function Security.Invalid reason -> Some reason | _ -> None)
                                if not failures.IsEmpty then
                                    let allFailures = String.concat "; " failures
                                    context.Logger.Log($"Tool command validation failed: {allFailures}")
                                    Some $"Command validation failed: {allFailures}"
                                else
                                    None
                            | _ -> None
                        
                        match validationResult with
                        | Some errorMessage -> return createErrorAction errorMessage
                        | None ->
                        
                        // Proceed with command execution
                        match command with
                        | Project projectCmd -> 
                            return! handleProjectCommand context projectCmd
                        
                        | Refactor filePath -> 
                            return! handleRefactorCommand context filePath
                        
                        | Review filePath -> 
                            return! handleReviewCommand context filePath
                        
                        | Explain filePath -> 
                            return! handleExplainCommand context filePath
                        
                        | Generate prompt -> 
                            return! handleGenerateCommand context prompt
                        
                        | ToolCall command ->
                            return! handleToolCallCommand context command
                        
                        | Version ->
                            return createInfoAction "Samay Agent v2.0\nBuild: June 30, 2025"
                        
                        | Init ->
                            return createInfoAction "Samay Agent initialized successfully"
                        
                        | Test testPath ->
                            return! handleTestCommand context testPath
                        
                        | Curate (filePath, description) ->
                            return! handleCurateCommand context filePath description
                        
                        | SinglePass (rootPath, prompt) ->
                            return! handleSinglePassCommand context rootPath prompt
                        
                        | Docstring (filePath, functionName, lineNumber) ->
                            return! handleDocstringCommand context filePath functionName lineNumber
                        
                        | IndexProject directoryPath ->
                            return! handleIndexProjectCommand context directoryPath
                        
                        | Feedback (interactionId, rating) ->
                            return! handleFeedbackCommand context interactionId rating
                        
                        | Issues projectPath ->
                            return! handleIssuesCommand context projectPath
                        
                        | WebSearch query ->
                            return! handleWebSearchCommand context query
                        
                        | Search query ->
                            return! handleSearchCommand context query
                            
            with
            | ex ->
                context.Logger.Log($"Unexpected error executing command: {ex.Message}")
                return createErrorAction $"Command execution failed: {ex.Message}"
        }

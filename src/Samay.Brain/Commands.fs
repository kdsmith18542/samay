module Commands

open System
open System.IO
open System.Threading.Tasks
open Samay.Brain.Types
open Samay.Brain.VectorIndex
open Samay.Brain.BrainConsultation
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
open Samay.Brain.ExecSecurity

/// Project-related commands
type ProjectCommand =
    | Create of name: string * rootPath: string
    | List
    | Info of projectId: string

/// Git-related commands
type GitCommand =
    | Status
    | Branch of branchName: string option
    | Commit of message: string * files: string list
    | Push of branch: string option
    | Pull
    | Log of maxResults: int option
    | Diff of filePath: string option
    | Blame of filePath: string
    | History of filePath: string * maxResults: int option
    | Stats of since: string option
    | IssueInfo of issueId: string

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
    | WebCrawl of url: string * maxPages: int * depth: int // Usage: /webcrawl <url> <maxPages> <depth>
    | Git of GitCommand
    | Version
    | Init



/// Command handler module
module CommandHandler =
    
    /// Creates an error action for display
    let createErrorAction (message: string) : Action =
        { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error: {message}"; Level = "error" } }

    /// Creates an info action for display  
    let createInfoAction (message: string) : Action =
        { ActionType = ActionType.DisplayMessage; Payload = box { Message = message; Level = "info" } }

    // Web crawling helper functions
    let private extractLinksFromHtml (html: string) (baseUrl: string) : string list =
        try
            let linkPattern = @"href=[""']([^""']+)[""']"
            let regex = System.Text.RegularExpressions.Regex(linkPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            let matches = regex.Matches(html)
            
            matches
            |> Seq.cast<System.Text.RegularExpressions.Match>
            |> Seq.map (fun m -> m.Groups.[1].Value)
            |> Seq.filter (fun link -> 
                not (link.StartsWith("#")) && 
                not (link.StartsWith("javascript:")) &&
                not (link.StartsWith("mailto:")) &&
                not (link.StartsWith("tel:"))
            )
            |> Seq.map (fun link ->
                if link.StartsWith("http") then
                    link
                else if link.StartsWith("/") then
                    let uri = System.Uri(baseUrl)
                    $"{uri.Scheme}://{uri.Host}{link}"
                else
                    let uri = System.Uri(baseUrl)
                    $"{uri.Scheme}://{uri.Host}/{link}"
            )
            |> Seq.distinct
            |> List.ofSeq
        with
        | _ -> []

    let private extractTitleFromHtml (html: string) : string =
        try
            let titlePattern = @"<title[^>]*>([^<]+)</title>"
            let regex = System.Text.RegularExpressions.Regex(titlePattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            let m = regex.Match(html)
            if m.Success then
                m.Groups.[1].Value.Trim()
            else
                "No title found"
        with
        | _ -> "No title found"

    let private extractDescriptionFromHtml (html: string) : string =
        try
            let descPattern = @"<meta[^>]*name=[""']description[""'][^>]*content=[""']([^""']+)[""']"
            let regex = System.Text.RegularExpressions.Regex(descPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            let m = regex.Match(html)
            if m.Success then
                m.Groups.[1].Value.Trim()
            else
                "No description found"
        with
        | _ -> "No description found"

    let private extractMainContent (html: string) : string =
        try
            // Remove script and style tags
            let cleanHtml = 
                System.Text.RegularExpressions.Regex.Replace(html, @"<script[^>]*>.*?</script>", "", System.Text.RegularExpressions.RegexOptions.Singleline ||| System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                |> fun s -> System.Text.RegularExpressions.Regex.Replace(s, @"<style[^>]*>.*?</style>", "", System.Text.RegularExpressions.RegexOptions.Singleline ||| System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            
            // Extract text from body
            let bodyPattern = @"<body[^>]*>(.*?)</body>"
            let regex = System.Text.RegularExpressions.Regex(bodyPattern, System.Text.RegularExpressions.RegexOptions.Singleline ||| System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            let m = regex.Match(cleanHtml)
            
            if m.Success then
                let bodyContent = m.Groups.[1].Value
                // Remove HTML tags and decode entities
                let textContent = 
                    System.Text.RegularExpressions.Regex.Replace(bodyContent, @"<[^>]+>", " ")
                    |> fun s -> System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ")
                    |> fun s -> s.Trim()
                
                if textContent.Length > 1000 then
                    textContent.Substring(0, 1000) + "..."
                else
                    textContent
            else
                "No main content found"
        with
        | _ -> "No main content found"

    let private extractContentBySelector (html: string) (selector: string) : string =
        try
            // Basic CSS selector implementation
            match selector.ToLower() with
            | "title" -> extractTitleFromHtml html
            | "body" -> extractMainContent html
            | s when s.StartsWith(".") ->
                // Class selector
                let className = s.Substring(1)
                let pattern = $@"<[^>]*class=[""'][^""']*{className}[^""']*[""'][^>]*>(.*?)</[^>]*>"
                let regex = System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.Singleline ||| System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                let matches = regex.Matches(html)
                if matches.Count > 0 then
                    matches
                    |> Seq.cast<System.Text.RegularExpressions.Match>
                    |> Seq.map (fun m -> m.Groups.[1].Value)
                    |> String.concat " "
                else
                    "No content found for selector"
            | s when s.StartsWith("#") ->
                // ID selector
                let idName = s.Substring(1)
                let pattern = $@"<[^>]*id=[""']{idName}[""'][^>]*>(.*?)</[^>]*>"
                let regex = System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.Singleline ||| System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                let m = regex.Match(html)
                if m.Success then
                    m.Groups.[1].Value
                else
                    "No content found for selector"
            | _ ->
                // Tag selector
                let pattern = $@"<{selector}[^>]*>(.*?)</{selector}>"
                let regex = System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.Singleline ||| System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                let matches = regex.Matches(html)
                if matches.Count > 0 then
                    matches
                    |> Seq.cast<System.Text.RegularExpressions.Match>
                    |> Seq.map (fun m -> m.Groups.[1].Value)
                    |> String.concat " "
                else
                    "No content found for selector"
        with
        | _ -> "Error extracting content for selector"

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
    let getEnrichedContext (context: CommandContext) (query: string) (filePath: string option) (category: string) (maxTokens: int) : Async<Result<ConsultationResult, string>> =
        async {
            try
                let request = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    Query = query
                    Context = {| 
                        ProjectId = Some context.ProjectId
                        FilePath = filePath
                        CurrentCommand = Some category
                    |}
                    MaxTokens = maxTokens
                }
                
                return! BrainConsultation.consultBrain context.Config context.Logger context.VectorIndexManager request
            with
            | ex ->
                context.Logger.Log($"Error in brain consultation: {ex.Message}")
                return Error $"Brain consultation failed: {ex.Message}"
        }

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
                let now = DateTimeOffset.UtcNow
                
                // Create project object
                let project = {
                    Id = projectId
                    Name = name
                    Description = $"Project created at {rootPath}"
                    Language = "unknown" // Will be detected during indexing
                    RootPath = rootPath
                    Framework = "unknown" // Will be detected during indexing
                    Status = "active"
                    CreatedAt = now
                    LastModified = now
                    Metadata = Map.empty
                }
                
                // Save project to database
                Database.saveProject context.Config project
                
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
                // Get projects from database
                let projects = Database.listProjects context.Config
                
                let msg = 
                    if projects.IsEmpty then
                        "No projects found."
                    else
                        projects 
                        |> List.map (fun p -> 
                            let createdStr = p.CreatedAt.ToString("yyyy-MM-dd HH:mm")
                            $"• {p.Name} ({p.Id}) - {p.Description}\n  Path: {p.RootPath}\n  Language: {p.Language}, Framework: {p.Framework}\n  Status: {p.Status}\n  Created: {createdStr}")
                        |> String.concat "\n\n"
                
                // Record learning feedback for project listing
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "project"
                    Context = "List projects"
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = Some $"Found {projects.Length} projects"
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                
                return createInfoAction ($"Projects:\n{msg}")
            | Info projectId ->
                // Get project from database
                let projectOpt = Database.getProject context.Config projectId
                
                let msg = 
                    match projectOpt with
                    | Some project ->
                        let createdStr = project.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss")
                        let modifiedStr = project.LastModified.ToString("yyyy-MM-dd HH:mm:ss")
                        $"# Project Information\n\n" +
                        $"**Name:** {project.Name}\n" +
                        $"**ID:** {project.Id}\n" +
                        $"**Description:** {project.Description}\n" +
                        $"**Root Path:** {project.RootPath}\n" +
                        $"**Language:** {project.Language}\n" +
                        $"**Framework:** {project.Framework}\n" +
                        $"**Status:** {project.Status}\n" +
                        $"**Created:** {createdStr}\n" +
                        $"**Last Modified:** {modifiedStr}\n" +
                        $"**Metadata:** {project.Metadata.Count} items"
                    | None ->
                        $"Project with ID '{projectId}' not found."
                
                // Record learning feedback for project info
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "project"
                    Context = $"Get info for project {projectId}"
                    WasSuccessful = projectOpt.IsSome
                    UserFeedback = None
                    LLMResponse = Some (if projectOpt.IsSome then "Project found" else "Project not found")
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
                    let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                    let! consultationResult = getEnrichedContext context $"Refactor {Path.GetFileName(filePath)}" (Some filePath) "refactor" 4000
                    let baseSystemPrompt = """You are a senior software engineer specializing in code refactoring. Analyze the provided code and suggest improvements covering:

1. **Code Structure**: Better organization, separation of concerns
2. **Performance**: Optimization opportunities, efficiency improvements
3. **Readability**: Clearer naming, better formatting, reduced complexity
4. **Maintainability**: Easier to modify and extend
5. **Best Practices**: Language-specific conventions and patterns
6. **Error Handling**: Robust error handling and validation

Provide specific, actionable refactoring suggestions with code examples."""

                    let enrichedSystemPrompt = 
                        match consultationResult with
                        | Ok consultation ->
                            let contextInfo = consultation.EnrichedContext.AssembledContext
                            baseSystemPrompt + $"\n\n{contextInfo}\n\nUser preferences: {consultation.RelevantUserPreferences}"
                        | Error _ -> baseSystemPrompt

                    let userPrompt = $"Please refactor this code file:\n\n**File:** {Path.GetFileName(filePath)}\n\n```\n{code}\n```\n\nProvide specific refactoring suggestions with code examples."

                    // Call LLM for refactoring suggestions
                    let! llmResult = context.LLMProvider.GetCompletionAsync(enrichedSystemPrompt, userPrompt)
                    
                    match llmResult with
                    | Ok refactoredCode ->
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "refactor"
                            Context = filePath
                            WasSuccessful = true
                            UserFeedback = None
                            LLMResponse = Some refactoredCode
                            ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        
                        do! recordInteractionFeedbackWithLearning context feedbackData consultationResult
                        
                        Reporting.reportStatus taskId "completed" "Finished" $"Refactor complete for {filePath}"
                        return { ActionType = ActionType.DisplayDiff; Payload = box { FilePath = filePath; OriginalCode = code; SuggestedCode = refactoredCode.Trim() } }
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

                    let userPrompt = $"Please review this code file:\n\n**File:** {Path.GetFileName(filePath)}\n\n```\n{code}\n```\n\nProvide a comprehensive code review with specific suggestions for improvement."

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
                            ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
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

                    let userPrompt = $"Please explain this code file in detail:\n\n**File:** {Path.GetFileName(filePath)}\n\n```\n{code}\n```\n\nProvide a comprehensive explanation that helps understand the code's purpose, structure, and implementation."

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

                let userPrompt = $"Please generate code for the following requirement:\n\n{prompt}\n\nGenerate clean, well-documented code that follows best practices for the appropriate programming language."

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
                        let mutable symbolDocs = []
                        for filePath in codeFiles do
                            try
                                let! content = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                                let language = getLanguageFromExtension (Path.GetExtension(filePath))
                                let symbols = extractSymbols content language
                                let symbolCount = countSymbols content language
                                
                                // Create document for each symbol
                                let fileDocs = symbols |> List.map (fun symbol ->
                                    {
                                        Id = $"{Path.GetFileName(filePath)}-{symbol.Name}-{symbol.LineNumber}"
                                        Document = $"Symbol: {symbol.Name} ({symbol.Type}) at line {symbol.LineNumber} in {Path.GetFileName(filePath)}"
                                        Metadata = Map.ofList [
                                            "type", box "symbol"
                                            "language", box language
                                            "filePath", box filePath
                                            "symbolName", box symbol.Name
                                            "symbolType", box symbol.Type
                                            "lineNumber", box symbol.LineNumber
                                        ]
                                    }
                                )
                                symbolDocs <- symbolDocs @ fileDocs
                            with
                            | ex ->
                                context.Logger.Log($"Error processing {filePath}: {ex.Message}")
                        
                        // Batch embed all symbols
                        context.Logger.LogInformation($"Embedding {symbolDocs.Length} symbols...")
                        let! embeddingResult = VectorIndex.addDocumentsBatch context.VectorIndexManager symbolDocs
                        
                        match embeddingResult with
                        | Ok _ ->
                            // Record learning feedback
                            let feedbackData = {
                                UserId = context.UserId
                                SessionId = context.SessionId
                                InteractionId = System.Guid.NewGuid().ToString()
                                Command = "indexproject"
                                Context = directoryPath
                                WasSuccessful = true
                                UserFeedback = None
                                LLMResponse = Some $"Indexed {symbolDocs.Length} symbols from {codeFiles.Length} files"
                                ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                                Timestamp = DateTimeOffset.UtcNow
                            }
                            
                            do! recordInteractionFeedback context.Config context.Logger feedbackData
                            
                            let message = $"# Project Indexing Complete\n\n**Directory:** {directoryPath}\n**Files Processed:** {codeFiles.Length}\n**Symbols Indexed:** {symbolDocs.Length}\n\n## Indexed Files:\n" +
                                          (codeFiles |> Array.map (fun f -> $"- {Path.GetFileName(f)}") |> String.concat "\n") +
                                          "\n\nAll symbols have been embedded and are now searchable."
                            
                            Reporting.reportStatus taskId "completed" "Finished" $"Indexed {symbolDocs.Length} symbols from {codeFiles.Length} files"
                            return createInfoAction message
                        | Error embeddingError ->
                            context.Logger.Log($"Embedding error: {embeddingError}")
                            return createErrorAction $"Failed to embed symbols: {embeddingError}"
                        
            with
            | ex ->
                context.Logger.Log($"Error indexing project: {ex.Message}")
                return createErrorAction $"Failed to index project: {ex.Message}"
        }

    /// Handles tool call command with enhanced context and learning
    let handleToolCallCommand (context: CommandContext) (command: string list) : Async<Action> =
        async {
            let taskId = "toolcall-" + System.Guid.NewGuid().ToString()
            Reporting.reportStatus taskId "running" "Starting" "Executing tool command..."
            try
                context.Logger.LogInformation("Executing tool command: " + String.concat " " command)
                // Get enriched context for tool execution
                let! consultationResult = getEnrichedContext context ("Execute tool: " + String.concat " " command) None "toolcall" 1500
                // Execute the command using the Exec module
                let execParams = { Command = command; Cwd = None; TimeoutMs = None; Environment = None }
                let! outputResult = ExecSecurity.executeCommand context.Logger execParams
                match outputResult with
                | Ok output ->
                    let commandJoined = String.concat " " command
                    let exitCode = output.ExitCode
                    let stdout = output.StandardOutput
                    let stderr = output.StandardError
                    let message =
                        if exitCode = 0 then
                            "# Tool Execution Successful\n\n" +
                            "**Command:** `" + commandJoined + "`\n" +
                            "**Exit Code:** " + string exitCode + "\n\n" +
                            "## Output:\n```\n" + stdout + "\n```"
                        else
                            "# Tool Execution Failed\n\n" +
                            "**Command:** `" + commandJoined + "`\n" +
                            "**Exit Code:** " + string exitCode + "\n\n" +
                            "## Error Output:\n```\n" + stderr + "\n```\n\n" +
                            "## Standard Output:\n```\n" + stdout + "\n```"
                    let commandStr = commandJoined
                    Reporting.reportStatus taskId "completed" "Finished" ("Tool execution complete: " + commandStr)
                    // Record learning feedback for tool execution
                    let feedbackData = {
                        UserId = context.UserId
                        SessionId = context.SessionId
                        InteractionId = System.Guid.NewGuid().ToString()
                        Command = "toolcall"
                        Context = commandStr
                        WasSuccessful = output.ExitCode = 0
                        UserFeedback = None
                        LLMResponse = Some ("Executed: " + commandStr + ", Exit Code: " + string output.ExitCode)
                        ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                        Timestamp = System.DateTimeOffset.UtcNow
                    }
                    do! recordInteractionFeedback context.Config context.Logger feedbackData
                    return createInfoAction message
                | Error errorMsg ->
                    return createErrorAction ("Tool execution failed: " + errorMsg)
            with
            | ex ->
                context.Logger.Log("Error executing tool: " + ex.Message)
                return createErrorAction ("Failed to execute tool: " + ex.Message)
        }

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
                    let! consultationResult = getEnrichedContext context $"Analyze issues in {projectPath}" None "issues" 2000
                    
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
                                                baseSystemPrompt + "\n\nRelevant conversation history:\n" + historyContext + "\n\nRelevant project context:\n" + projectContext + "\n\nUser preferences: " + consultation.RelevantUserPreferences
                                            | Error _ -> baseSystemPrompt
                                        
                                        let userPrompt = "Analyze this " + language + " file for issues:\n\nFile: " + relativePath + "\n```" + language + "\n" + fileContent + "\n```"
                                        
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
                        LLMResponse = Some ("Found " + string totalIssues + " issues")
                        ContextUsed = 
                            match consultationResult with 
                            | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) 
                            | Error _ -> []
                        Timestamp = DateTimeOffset.UtcNow
                    }
                    
                    do! recordInteractionFeedback context.Config context.Logger feedbackData
                    
                    let message = "# Code Issue Analysis Complete\n\n" +
                                  "**Project:** " + projectPath + "\n" +
                                  "**Files Analyzed:** " + string codeFiles.Length + "\n" +
                                  "**Total Issues Found:** " + string totalIssues + "\n\n" +
                                  "## Issue Summary:\n" +
                                  "- 🔒 **Security Issues:** " + string securityIssues + "\n" +
                                  "- ⚡ **Performance Issues:** " + string performanceIssues + "\n" +
                                  "- 🔧 **Code Quality Issues:** " + string codeQualityIssues + "\n\n" +
                                  "## Detailed Issues:\n" + String.Join("\n", issueDetails) +
                                  "\n\nUse `/refactor` on specific files to get AI-powered suggestions for fixing these issues."
                    // Fix for FS0001: Assign if-expression to a value and return it
                    let finalMessage =
                        if totalIssues = 0 then
                            message + "\n\n✅ No major issues detected! Your code looks good."
                        else
                            message
                    Reporting.reportStatus taskId "completed" "Finished" ("Issue analysis complete for " + projectPath)
                    return createInfoAction finalMessage
            with
            | ex ->
                context.Logger.Log("Error analyzing issues in " + projectPath + ": " + ex.Message)
                return createErrorAction ("Failed to analyze issues: " + ex.Message)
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
                
                // Determine test framework and execute tests
                let! testResult = 
                    async {
                        try
                            let fileExtension = Path.GetExtension(testPath).ToLower()
                            let fileName = Path.GetFileName(testPath)
                            
                            match fileExtension with
                            | ".fs" ->
                                // F# test execution
                                if fileName.Contains("test") || fileName.Contains("spec") then
                                    // Try to run with dotnet test
                                    let projectDir = Path.GetDirectoryName(testPath)
                                    let! execResult = ExecSecurity.executeCommand context.Logger { 
                                        Command = ["dotnet"; "test"; "--verbosity"; "quiet"]; 
                                        Cwd = Some projectDir; 
                                        TimeoutMs = Some 30000; 
                                        Environment = None 
                                    }
                                    match execResult with
                                    | Ok output when output.ExitCode = 0 ->
                                        return $"✅ F# tests passed for {fileName}\n\n{output.StandardOutput}"
                                    | Ok output ->
                                        return $"❌ F# tests failed for {fileName}\n\n{output.StandardError}"
                                    | Error err ->
                                        return $"⚠️ Could not run F# tests for {fileName}: {err}"
                                else
                                    return $"ℹ️ No test framework detected for {fileName}. Use '/generate' to create tests."
                            
                            | ".cs" ->
                                // C# test execution
                                if fileName.Contains("test") || fileName.Contains("spec") then
                                    let projectDir = Path.GetDirectoryName(testPath)
                                    let! execResult = ExecSecurity.executeCommand context.Logger { 
                                        Command = ["dotnet"; "test"; "--verbosity"; "quiet"]; 
                                        Cwd = Some projectDir; 
                                        TimeoutMs = Some 30000; 
                                        Environment = None 
                                    }
                                    match execResult with
                                    | Ok output when output.ExitCode = 0 ->
                                        return $"✅ C# tests passed for {fileName}\n\n{output.StandardOutput}"
                                    | Ok output ->
                                        return $"❌ C# tests failed for {fileName}\n\n{output.StandardError}"
                                    | Error err ->
                                        return $"⚠️ Could not run C# tests for {fileName}: {err}"
                                else
                                    return $"ℹ️ No test framework detected for {fileName}. Use '/generate' to create tests."
                            
                            | ".py" ->
                                // Python test execution
                                if fileName.Contains("test") || fileName.Contains("spec") then
                                    let projectDir = Path.GetDirectoryName(testPath)
                                    let! execResult = ExecSecurity.executeCommand context.Logger { 
                                        Command = ["python"; "-m"; "pytest"; testPath; "-v"]; 
                                        Cwd = Some projectDir; 
                                        TimeoutMs = Some 30000; 
                                        Environment = None 
                                    }
                                    match execResult with
                                    | Ok output when output.ExitCode = 0 ->
                                        return $"✅ Python tests passed for {fileName}\n\n{output.StandardOutput}"
                                    | Ok output ->
                                        return $"❌ Python tests failed for {fileName}\n\n{output.StandardError}"
                                    | Error err ->
                                        return $"⚠️ Could not run Python tests for {fileName}: {err}"
                                else
                                    return $"ℹ️ No test framework detected for {fileName}. Use '/generate' to create tests."
                            
                            | ".js" | ".ts" ->
                                // JavaScript/TypeScript test execution
                                if fileName.Contains("test") || fileName.Contains("spec") then
                                    let projectDir = Path.GetDirectoryName(testPath)
                                    let! execResult = ExecSecurity.executeCommand context.Logger { 
                                        Command = ["npm"; "test"]; 
                                        Cwd = Some projectDir; 
                                        TimeoutMs = Some 30000; 
                                        Environment = None 
                                    }
                                    match execResult with
                                    | Ok output when output.ExitCode = 0 ->
                                        return $"✅ JavaScript/TypeScript tests passed for {fileName}\n\n{output.StandardOutput}"
                                    | Ok output ->
                                        return $"❌ JavaScript/TypeScript tests failed for {fileName}\n\n{output.StandardError}"
                                    | Error err ->
                                        return $"⚠️ Could not run JavaScript/TypeScript tests for {fileName}: {err}"
                                else
                                    return $"ℹ️ No test framework detected for {fileName}. Use '/generate' to create tests."
                            
                            | _ ->
                                return $"ℹ️ Test execution not supported for {fileExtension} files. Use '/generate' to create tests."
                        
                        with
                        | ex ->
                            return $"❌ Error executing tests for {testPath}: {ex.Message}"
                    }
                
                // Record learning feedback
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "test"
                    Context = testPath
                    WasSuccessful = true
                    UserFeedback = None
                    LLMResponse = Some testResult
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
                return createInfoAction testResult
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
                
                let baseSystemPrompt = $"""You are an expert {language} developer. Curate and improve the provided code based on the user's description. Focus on:
1. Code quality and readability
2. Correctness and best practices
3. Documentation and comments
4. Security and performance
5. Testability

Return the improved code with comments explaining the changes."""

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

Return the improved code and explain the changes."""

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
                    | Ok content -> $"""# Code Curation Complete

**File:** {filePath}
**Description:** {description}

## Curated Code:

```{language}
{content}
```"""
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
                    let formattedResult = $"""# Docstring for {target}

**File:** {filePath}

## Generated Documentation:

```{language}
{result}
```"""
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
                        $"""# Web Search Result for: "{query}"

{answer}"""
                    else
                        $"""# Web Search Result for: "{query}"

No direct answer found. [View on DuckDuckGo](https://duckduckgo.com/?q={System.Uri.EscapeDataString(query)})"""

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
                        let message = $"""# Search Results for: "{query}"

No results found in the project database for your query."""
                        return createInfoAction message
                    else
                        let docs = 
                            match results.Documents with
                            | hd :: _ -> hd
                            | [] -> []
                        
                        if docs.IsEmpty then
                            let message = $"""# Search Results for: "{query}"

No results found in the project database for your query."""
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
                                    $"""**{i + 1}. {source}** (Similarity: {similarity:F3})
```
{preview}
```
"""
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

    /// Handle Git commands
    let handleGitCommand (context: CommandContext) (gitCmd: GitCommand) : Async<Action> =
        async {
            let taskId = $"git-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" "Executing Git command..."
            try
                context.Logger.LogInformation($"Executing Git command: {gitCmd}")
                
                let workingDir = Directory.GetCurrentDirectory()
                
                if not (GitIntegration.isGitRepository workingDir) then
                    return createErrorAction "Not in a git repository"
                else
                    match gitCmd with
                    | Status ->
                        let! repoInfo = async { return GitIntegration.getRepositoryInfo workingDir }
                        let! status = async { return GitIntegration.getWorkingDirectoryStatus workingDir }
                        
                        match repoInfo, status with
                        | Ok repo, Ok fileStatus ->
                            let statusText = 
                                if repo.IsClean then "Clean" 
                                else "Modified"
                            
                            let fileList = 
                                fileStatus 
                                |> List.map (fun f -> $"• {f.FilePath} ({f.Status})")
                                |> String.concat "\n"
                            
                            let message = 
                                "# Git Repository Status\n\n" +
                                "**Repository:** " + repo.WorkingDirectory + "\n" +
                                "**Branch:** " + repo.CurrentBranch + "\n" +
                                "**Status:** " + statusText + "\n" +
                                "**Remote:** " + (repo.RemoteUrl |> Option.defaultValue "None") + "\n\n" +
                                "## File Changes:\n" + fileList
                            
                            return createInfoAction message
                        | Error msg, _ -> return createErrorAction $"Failed to get repository info: {msg}"
                        | _, Error msg -> return createErrorAction $"Failed to get status: {msg}"
                    
                    | Branch branchName ->
                        match branchName with
                        | Some name ->
                            // Create new branch
                            match GitIntegration.createIssueBranch workingDir "new-branch" (Some name) with
                            | Ok branch -> return createInfoAction $"Created and switched to branch: {branch}"
                            | Error msg -> return createErrorAction $"Failed to create branch: {msg}"
                        | None ->
                            // List branches
                            match GitIntegration.getBranches workingDir with
                            | Ok branches ->
                                let branchList = 
                                    branches 
                                    |> List.map (fun b -> 
                                        let current = if b.IsCurrent then " (current)" else ""
                                        let dateStr = b.LastCommitDate.ToString("yyyy-MM-dd HH:mm")
                                        $"• {b.Name}{current} - {dateStr}"
                                    )
                                    |> String.concat "\n"
                                
                                let message = "# Git Branches\n\n" + branchList
                                return createInfoAction message
                            | Error msg -> return createErrorAction $"Failed to get branches: {msg}"
                    
                    | Commit (message, files) ->
                        match GitIntegration.commitIssueChanges workingDir "issue" message files with
                        | Ok result -> return createInfoAction $"Commit successful: {result}"
                        | Error msg -> return createErrorAction $"Failed to commit: {msg}"
                    
                    | Push branch ->
                        let branchName = branch |> Option.defaultValue "current"
                        match GitIntegration.pushChanges workingDir branchName with
                        | Ok result -> return createInfoAction $"Push successful: {result}"
                        | Error msg -> return createErrorAction $"Failed to push: {msg}"
                    
                    | Pull ->
                        match GitIntegration.pullLatestChanges workingDir with
                        | Ok result -> return createInfoAction $"Pull successful: {result}"
                        | Error msg -> return createErrorAction $"Failed to pull: {msg}"
                    
                    | Log maxResults ->
                        let limit = maxResults |> Option.defaultValue 10
                        match GitIntegration.findCommitsByPattern workingDir "" limit with
                        | Ok commits ->
                            let commitList = 
                                commits.Split('\n') 
                                |> Array.filter (fun s -> s.Trim() <> "")
                                |> Array.map (fun c -> $"• {c}")
                                |> String.concat "\n"
                            
                            let message = "# Git Log (Last " + string limit + " commits)\n\n" + commitList
                            return createInfoAction message
                        | Error msg -> return createErrorAction $"Failed to get log: {msg}"
                    
                    | Diff filePath ->
                        let diffCmd = 
                            match filePath with
                            | Some path -> ["diff"; "--"; path]
                            | None -> ["diff"]
                        
                        match GitIntegration.executeGitCommand workingDir diffCmd with
                        | Ok diff ->
                            let message = 
                                match filePath with
                                | Some path -> $"# Git Diff: {path}\n\n```diff\n{diff}\n```"
                                | None -> $"# Git Diff\n\n```diff\n{diff}\n```"
                            
                            return createInfoAction message
                        | Error msg -> return createErrorAction $"Failed to get diff: {msg}"
                    
                    | Blame filePath ->
                        match GitIntegration.getFileBlame workingDir filePath with
                        | Ok blame ->
                            let message = $"# Git Blame: {filePath}\n\n```\n{blame}\n```"
                            return createInfoAction message
                        | Error msg -> return createErrorAction $"Failed to get blame: {msg}"
                    
                    | History (filePath, maxResults) ->
                        let limit = maxResults |> Option.defaultValue 10
                        match GitIntegration.getFileHistory workingDir filePath limit with
                        | Ok history ->
                            let historyList = 
                                history.Split('\n') 
                                |> Array.filter (fun s -> s.Trim() <> "")
                                |> Array.map (fun h -> $"• {h}")
                                |> String.concat "\n"
                            
                            let message = "# File History: " + filePath + "\n\n" + historyList
                            return createInfoAction message
                        | Error msg -> return createErrorAction $"Failed to get file history: {msg}"
                    
                    | Stats since ->
                        let sinceDate = 
                            since 
                            |> Option.bind (fun s -> 
                                match DateTime.TryParse(s) with
                                | true, date -> Some date
                                | false, _ -> None
                            )
                        
                        match GitIntegration.getCommitStats workingDir sinceDate with
                        | Ok stats ->
                            let statsList = 
                                stats 
                                |> List.map (fun (author, commits) -> "• " + author + ": " + string commits + " commits")
                                |> String.concat "\n"
                            
                            let sinceText = 
                                match sinceDate with
                                | Some d -> let dateStr = d.ToString("yyyy-MM-dd") in " since " + dateStr
                                | None -> ""
                            
                            let message = "# Commit Statistics" + sinceText + "\n\n" + statsList
                            return createInfoAction message
                        | Error msg -> return createErrorAction $"Failed to get stats: {msg}"
                    
                    | IssueInfo issueId ->
                        match GitIntegration.getIssueGitInfo issueId with
                        | Ok gitInfo ->
                            let commitList = 
                                gitInfo.RelatedCommits 
                                |> List.take 5
                                |> List.map (fun c -> $"• {c}")
                                |> String.concat "\n"
                            
                            let mergeList = 
                                gitInfo.MergeCommits 
                                |> List.take 3
                                |> List.map (fun c -> $"• {c}")
                                |> String.concat "\n"
                            
                            let fileList = 
                                gitInfo.FileChanges 
                                |> List.take 10
                                |> List.map (fun f -> $"• {f}")
                                |> String.concat "\n"
                            
                            let statusText = if gitInfo.Repository.IsClean then "Clean" else "Modified"
                            let solutionCode = gitInfo.SolutionCode |> Option.defaultValue "[No solution code found]"
                            let message = 
                                "# Git Information for Issue " + issueId + "\n\n" +
                                "**Repository:** " + gitInfo.Repository.WorkingDirectory + "\n" +
                                "**Branch:** " + gitInfo.Repository.CurrentBranch + "\n" +
                                "**Status:** " + statusText + "\n\n" +
                                "## Related Commits:\n" + commitList + "\n\n" +
                                "## Merge Commits:\n" + mergeList + "\n\n" +
                                "## Changed Files:\n" + fileList + "\n\n" +
                                "## Solution Code:\n" + solutionCode
                            
                            return createInfoAction message
                        | Error msg -> return createErrorAction $"Failed to get issue info: {msg}"
            
            with
            | ex ->
                context.Logger.Log($"Error executing Git command: {ex.Message}")
                return createErrorAction $"Git command failed: {ex.Message}"
        }

    /// Handle web crawl command
    let public handleWebCrawlCommand (context: CommandContext) (url: string) (maxPages: int) (depth: int) : Async<Action> =
        async {
            let taskId = $"webcrawl-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Crawling {url} (max {maxPages} pages, depth {depth})..."
            try
                context.Logger.LogInformation($"Web crawling: {url} with maxPages={maxPages}, depth={depth}")
                
                // Validate URL
                let urlValidation = 
                    if not (System.Uri.IsWellFormedUriString(url, System.UriKind.Absolute)) then
                        Some (createErrorAction $"Invalid URL format: {url}")
                    else
                        None
                
                match urlValidation with
                | Some errorAction -> return errorAction
                | None -> 
                    // Continue with web crawling
                
                // Get enriched context for web crawling
                let! consultationResult = getEnrichedContext context $"Crawl website {url}" None "webcrawl" 2000
                
                use client = new System.Net.Http.HttpClient()
                client.Timeout <- System.TimeSpan.FromSeconds(30)
                
                let visitedUrls = System.Collections.Generic.HashSet<string>()
                let results = ResizeArray<string>()
                let queue = System.Collections.Generic.Queue<string * int>() // URL * current depth
                
                // Start with the initial URL
                queue.Enqueue(url, 0)
                
                let rec crawlPage (currentUrl: string) (currentDepth: int) =
                    async {
                        if visitedUrls.Count >= maxPages || currentDepth > depth || visitedUrls.Contains(currentUrl) then
                            return ()
                        
                        visitedUrls.Add(currentUrl) |> ignore
                        
                        try
                            context.Logger.LogInformation($"Crawling: {currentUrl} (depth {currentDepth})")
                            
                            let! response = client.GetAsync(currentUrl) |> Async.AwaitTask
                            if response.IsSuccessStatusCode then
                                let! html = response.Content.ReadAsStringAsync() |> Async.AwaitTask
                                
                                // Extract page information
                                let title = extractTitleFromHtml html
                                let description = extractDescriptionFromHtml html
                                let content = extractMainContent html
                                
                                let pageResult = $"## {title}\n\n**URL:** {currentUrl}\n**Description:** {description}\n\n**Content:**\n{content}\n\n---\n"
                                results.Add(pageResult)
                                
                                // Extract links for next level crawling
                                if currentDepth < depth then
                                    let links = extractLinksFromHtml html currentUrl
                                    for link in links do
                                        if not (visitedUrls.Contains(link)) && visitedUrls.Count < maxPages then
                                            queue.Enqueue(link, currentDepth + 1)
                                
                                context.Logger.LogInformation($"Successfully crawled: {currentUrl}")
                            else
                                context.Logger.LogWarning($"Failed to crawl {currentUrl}: HTTP {int response.StatusCode}")
                        
                        with
                        | ex ->
                            context.Logger.LogWarning($"Error crawling {currentUrl}: {ex.Message}")
                    }
                
                // Process the queue
                while queue.Count > 0 && visitedUrls.Count < maxPages do
                    let (nextUrl, nextDepth) = queue.Dequeue()
                    do! crawlPage nextUrl nextDepth
                
                // Record learning feedback
                let feedbackData = {
                    UserId = context.UserId
                    SessionId = context.SessionId
                    InteractionId = System.Guid.NewGuid().ToString()
                    Command = "webcrawl"
                    Context = $"{url} (maxPages={maxPages}, depth={depth})"
                    WasSuccessful = results.Count > 0
                    UserFeedback = None
                    LLMResponse = Some $"Crawled {results.Count} pages from {url}"
                    ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                    Timestamp = DateTimeOffset.UtcNow
                }
                
                do! recordInteractionFeedback context.Config context.Logger feedbackData
                
                // Record interaction for learning
                let interaction = {
                    Id = Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                    ProjectId = context.ProjectId
                    Role = "user"
                    Content = $"/webcrawl {url} {maxPages} {depth}"
                    QualityRating = 3
                }
                Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore

                // Fix for FS0001: Assign if-expression to a value and return it
                let messageContent =
                    if results.Count > 0 then
                        $"# Web Crawl Results for: {url}\n\n**Pages Crawled:** {results.Count}\n**Max Pages:** {maxPages}\n**Max Depth:** {depth}\n\n" +
                        String.concat "\n" results
                    else
                        $"# Web Crawl Results for: {url}\n\nNo pages were successfully crawled. This could be due to:\n- Network connectivity issues\n- Invalid URL format\n- Server blocking requests\n- No accessible content found"
                
                Reporting.reportStatus taskId "completed" "Finished" $"Web crawl completed: {results.Count} pages from {url}"
                return createInfoAction messageContent
            with ex ->
                context.Logger.Log($"Error during web crawl: {ex.Message}")
                return createErrorAction $"Failed to crawl website: {ex.Message}"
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
                        | Git gitCmd -> 
                            let gitData = 
                                match gitCmd with
                                | Status -> "status"
                                | Branch name -> "branch " + (name |> Option.defaultValue "")
                                | Commit (msg, files) -> "commit " + msg + " " + (String.concat " " files)
                                | Push branch -> "push " + (branch |> Option.defaultValue "")
                                | Pull -> "pull"
                                | Log maxResults -> "log " + (maxResults |> Option.map string |> Option.defaultValue "")
                                | Diff filePath -> "diff " + (filePath |> Option.defaultValue "")
                                | Blame filePath -> "blame " + filePath
                                | History (filePath, maxResults) -> "history " + filePath + " " + (maxResults |> Option.map string |> Option.defaultValue "")
                                | Stats since -> "stats " + (since |> Option.defaultValue "")
                                | IssueInfo issueId -> "issue-info " + issueId
                            (gitData, None, "git")
                        | Version -> ("version", None, "version")
                        | Init -> ("init", None, "init")
                        | Project _ -> ("project", None, "project")
                        | WebCrawl (url, maxPages, depth) -> (String.concat " " [url; maxPages.ToString(); depth.ToString()], None, "webcrawl")
                    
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
                        
                        | Git gitCmd ->
                            return! handleGitCommand context gitCmd
                        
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
                        
                        | WebCrawl (url, maxPages, depth) ->
                            return! handleWebCrawlCommand context url maxPages depth
                            
            with
            | ex ->
                context.Logger.Log($"Unexpected error executing command: {ex.Message}")
                return createErrorAction $"Command execution failed: {ex.Message}"
        }





    /// Handle web scrape command - extract content from a URL using optional CSS selector
    let handleWebScrapeCommand (context: CommandContext) (url: string) (selector: string option) : Async<Action> =
        async {
            let taskId = $"webscrape-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Scraping {url}..."
            try
                context.Logger.LogInformation($"Web scraping: {url} with selector: {selector}")
                
                // Validate URL
                if not (System.Uri.IsWellFormedUriString(url, System.UriKind.Absolute)) then
                    return! async.Return (createErrorAction $"Invalid URL format: {url}")
                else
                    // Get enriched context for web scraping
                    let! consultationResult = getEnrichedContext context $"Scrape content from {url}" None "webscrape" 1500
                    use client = new System.Net.Http.HttpClient()
                    client.Timeout <- System.TimeSpan.FromSeconds(30)
                    let! response = client.GetAsync(url) |> Async.AwaitTask
                    if not response.IsSuccessStatusCode then
                        return! async.Return (createErrorAction $"Failed to fetch {url}: HTTP {int response.StatusCode}")
                    else
                        let! html = response.Content.ReadAsStringAsync() |> Async.AwaitTask
                        // Extract content based on selector
                        let extractedContent = 
                            match selector with
                            | Some sel -> extractContentBySelector html sel
                            | None -> extractMainContent html
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "webscrape"
                            Context = url + " (selector: " + (selector |> Option.defaultValue "none") + ")"
                            WasSuccessful = not (String.IsNullOrWhiteSpace(extractedContent))
                            UserFeedback = None
                            LLMResponse = Some extractedContent
                            ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        do! recordInteractionFeedback context.Config context.Logger feedbackData
                        // Record interaction for learning
                        let interaction = {
                            Id = Guid.NewGuid().ToString()
                            Timestamp = DateTimeOffset.UtcNow
                            ProjectId = context.ProjectId
                            Role = "user"
                            Content = "/webscrape " + url + " " + (selector |> Option.defaultValue "")
                            QualityRating = 3
                        }
                        Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                        let message = "# Web Scrape Results for: " + url + "\n\n**Selector:** " + (selector |> Option.defaultValue "main content") + "\n\n**Extracted Content:**\n\n" + extractedContent
                        Reporting.reportStatus taskId "completed" "Finished" $"Web scrape completed for {url}"
                        return createInfoAction message
            with ex ->
                context.Logger.Log($"Error during web scrape: {ex.Message}")
                return createErrorAction $"Failed to scrape website: {ex.Message}"
        }

    /// Handle web extract links command - extract links from a URL with optional filtering
    let handleWebExtractLinksCommand (context: CommandContext) (url: string) (filter: string option) : Async<Action> =
        async {
            let taskId = $"webextractlinks-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Extracting links from {url}..."
            try
                context.Logger.LogInformation($"Web extract links: {url} with filter: {filter}")
                // Validate URL
                if not (System.Uri.IsWellFormedUriString(url, System.UriKind.Absolute)) then
                    return! async.Return (createErrorAction $"Invalid URL format: {url}")
                else
                    // Get enriched context for link extraction
                    let! consultationResult = getEnrichedContext context $"Extract links from {url}" None "webextractlinks" 1500
                    use client = new System.Net.Http.HttpClient()
                    client.Timeout <- System.TimeSpan.FromSeconds(30)
                    let! response = client.GetAsync(url) |> Async.AwaitTask
                    if not response.IsSuccessStatusCode then
                        return! async.Return (createErrorAction $"Failed to fetch {url}: HTTP {int response.StatusCode}")
                    else
                        let! html = response.Content.ReadAsStringAsync() |> Async.AwaitTask
                        // Extract all links
                        let allLinks = extractLinksFromHtml html url
                        // Apply filter if provided
                        let filteredLinks = 
                            match filter with
                            | Some filterText -> 
                                allLinks |> List.filter (fun link -> 
                                    link.ToLower().Contains(filterText.ToLower()) ||
                                    link.Contains(filterText)
                                )
                            | None -> allLinks
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "webextractlinks"
                            Context = url + " (filter: " + (filter |> Option.defaultValue "none") + ")"
                            WasSuccessful = filteredLinks.Length > 0
                            UserFeedback = None
                            LLMResponse = Some $"Found {filteredLinks.Length} links"
                            ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        do! recordInteractionFeedback context.Config context.Logger feedbackData
                        // Record interaction for learning
                        let interaction = {
                            Id = Guid.NewGuid().ToString()
                            Timestamp = DateTimeOffset.UtcNow
                            ProjectId = context.ProjectId
                            Role = "user"
                            Content = "/webextractlinks " + url + " " + (filter |> Option.defaultValue "")
                            QualityRating = 3
                        }
                        Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                        let linksList = filteredLinks |> List.mapi (fun i link -> $"{i + 1}. {link}") |> String.concat "\n"
                        let message = "# Web Link Extraction Results for: " + url + "\n\n**Filter:** " + (filter |> Option.defaultValue "none") + "\n**Total Links Found:** " + string filteredLinks.Length + "\n\n**Links:**\n\n" + linksList
                        Reporting.reportStatus taskId "completed" "Finished" $"Link extraction completed: {filteredLinks.Length} links from {url}"
                        return createInfoAction message
            with ex ->
                context.Logger.Log($"Error during link extraction: {ex.Message}")
                return createErrorAction $"Failed to extract links: {ex.Message}"
        }

    /// Handle web download command - download files from URLs with optional destination
    let handleWebDownloadCommand (context: CommandContext) (url: string) (destination: string option) : Async<Action> =
        async {
            let taskId = $"webdownload-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Downloading from {url}..."
            try
                context.Logger.LogInformation($"Web download: {url} to destination: {destination}")
                // Validate URL
                if not (System.Uri.IsWellFormedUriString(url, System.UriKind.Absolute)) then
                    return! async.Return (createErrorAction $"Invalid URL format: {url}")
                else
                    // Get enriched context for file download
                    let! consultationResult = getEnrichedContext context $"Download file from {url}" None "webdownload" 1500
                    use client = new System.Net.Http.HttpClient()
                    client.Timeout <- System.TimeSpan.FromSeconds(60) // Longer timeout for downloads
                    let! response = client.GetAsync(url) |> Async.AwaitTask
                    if not response.IsSuccessStatusCode then
                        return! async.Return (createErrorAction $"Failed to download {url}: HTTP {int response.StatusCode}")
                    else
                        // Determine destination path
                        let destinationPath = 
                            match destination with
                            | Some dest -> dest
                            | None -> 
                                let uri = System.Uri(url)
                                let fileName = Path.GetFileName(uri.LocalPath)
                                if String.IsNullOrEmpty(fileName) then
                                    $"download_{Guid.NewGuid()}.bin"
                                else
                                    fileName
                        // Ensure directory exists
                        let directory = Path.GetDirectoryName(destinationPath)
                        if not (String.IsNullOrEmpty(directory)) && not (Directory.Exists(directory)) then
                            Directory.CreateDirectory(directory) |> ignore
                        // Download the file
                        let! fileBytes = response.Content.ReadAsByteArrayAsync() |> Async.AwaitTask
                        do! File.WriteAllBytesAsync(destinationPath, fileBytes) |> Async.AwaitTask
                        // Get file info
                        let fileInfo = FileInfo(destinationPath)
                        let fileSize = fileInfo.Length
                        let fileSizeFormatted = 
                            if fileSize < 1024L then $"{fileSize} B"
                            elif fileSize < 1024L * 1024L then $"{fileSize / 1024L} KB"
                            else $"{fileSize / (1024L * 1024L)} MB"
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "webdownload"
                            Context = $"{url} -> {destinationPath}"
                            WasSuccessful = true
                            UserFeedback = None
                            LLMResponse = Some $"Downloaded {fileSizeFormatted} to {destinationPath}"
                            ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        do! recordInteractionFeedback context.Config context.Logger feedbackData
                        // Record interaction for learning
                        let interaction = {
                            Id = Guid.NewGuid().ToString()
                            Timestamp = DateTimeOffset.UtcNow
                            ProjectId = context.ProjectId
                            Role = "user"
                            Content = "/webdownload " + url + " " + (destination |> Option.defaultValue "")
                            QualityRating = 3
                        }
                        Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                        let message = $"# Web Download Complete\n\n**URL:** {url}\n**Destination:** {destinationPath}\n**File Size:** {fileSizeFormatted}\n**Status:** Successfully downloaded"
                        Reporting.reportStatus taskId "completed" "Finished" $"Download completed: {fileSizeFormatted} to {destinationPath}"
                        return createInfoAction message
            with ex ->
                context.Logger.Log($"Error during file download: {ex.Message}")
                return createErrorAction $"Failed to download file: {ex.Message}"
        }

    /// Handle database query command - execute database queries and return results
    let handleDatabaseQueryCommand (context: CommandContext) (query: string) : Async<Action> =
        async {
            let taskId = $"databasequery-{Guid.NewGuid()}"
            Reporting.reportStatus taskId "running" "Starting" $"Executing database query..."
            try
                context.Logger.LogInformation($"Database query: {query}")
                
                // Get enriched context for database query
                let! consultationResult = getEnrichedContext context $"Execute database query: {query}" None "databasequery" 1500
                
                // Basic SQL injection prevention (simple check for dangerous keywords)
                let dangerousKeywords = ["DROP"; "DELETE"; "TRUNCATE"; "ALTER"; "CREATE"; "INSERT"; "UPDATE"]
                let hasDangerousKeyword = dangerousKeywords |> List.exists (fun keyword -> 
                    query.ToUpper().Contains(keyword)
                )
                
                if hasDangerousKeyword then
                    return! async.Return (createErrorAction $"Query contains potentially dangerous keywords. Only SELECT queries are allowed for security reasons.")
                else
                    // Implement real database query execution
                    let queryResult = 
                        try
                            if not (query.ToUpper().Contains("SELECT")) then
                                Error "Only SELECT queries are supported for security reasons."
                            else
                                // Execute the query using the database connection
                                use conn = new Microsoft.Data.Sqlite.SqliteConnection(context.Config.DbConnectionString)
                                conn.Open()
                                use cmd = new Microsoft.Data.Sqlite.SqliteCommand(query, conn)
                                use reader = cmd.ExecuteReader()
                                
                                let results = ResizeArray<string>()
                                let columnNames = ResizeArray<string>()
                                
                                // Get column names
                                for i = 0 to reader.FieldCount - 1 do
                                    columnNames.Add(reader.GetName(i))
                                
                                // Build header
                                let header = "| " + (columnNames |> String.concat " | ") + " |"
                                let separator = "| " + (columnNames |> Seq.map (fun _ -> "---") |> String.concat " | ") + " |"
                                results.Add(header)
                                results.Add(separator)
                                
                                // Read data rows
                                let mutable rowCount = 0
                                while reader.Read() && rowCount < 100 do // Limit to 100 rows for safety
                                    let row = ResizeArray<string>()
                                    for i = 0 to reader.FieldCount - 1 do
                                        let value = if reader.IsDBNull(i) then "NULL" else reader.GetValue(i).ToString()
                                        row.Add(value)
                                    results.Add("| " + (row |> String.concat " | ") + " |")
                                    rowCount <- rowCount + 1
                                
                                if rowCount >= 100 then
                                    results.Add($"\n*Note: Limited to first 100 rows for performance*")
                                
                                Ok (String.concat "\n" results)
                        with
                        | ex -> Error $"Query execution failed: {ex.Message}"
                    
                    match queryResult with
                    | Ok result ->
                        // Record learning feedback
                        let feedbackData = {
                            UserId = context.UserId
                            SessionId = context.SessionId
                            InteractionId = System.Guid.NewGuid().ToString()
                            Command = "databasequery"
                            Context = query
                            WasSuccessful = true
                            UserFeedback = None
                            LLMResponse = Some result
                            ContextUsed = match consultationResult with | Ok c -> c.EnrichedContext.RelevantHistory |> List.map (fun e -> e.Id) | Error _ -> []
                            Timestamp = DateTimeOffset.UtcNow
                        }
                        
                        do! recordInteractionFeedback context.Config context.Logger feedbackData
                        
                        // Record interaction for learning
                        let interaction = {
                            Id = Guid.NewGuid().ToString()
                            Timestamp = DateTimeOffset.UtcNow
                            ProjectId = context.ProjectId
                            Role = "user"
                            Content = $"/databasequery {query}"
                            QualityRating = 3
                        }
                        Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore
                        
                        let message = $"# Database Query Results\n\n**Query:** `{query}`\n\n**Results:**\n\n```\n{result}\n```"
                        
                        Reporting.reportStatus taskId "completed" "Finished" "Database query executed successfully"
                        return createInfoAction message
                        
                    | Error errorMsg ->
                        return! async.Return (createErrorAction $"Database query failed: {errorMsg}")
                    
            with ex ->
                context.Logger.Log($"Error executing database query: {ex.Message}")
                return! async.Return (createErrorAction $"Failed to execute database query: {ex.Message}")
        }

    // Public wrapper functions for ToolRegistry access
    let handleWebCrawlCommandWrapper (context: CommandContext) (url: string) (maxPages: int) (depth: int) : Async<Action> = 
        handleWebCrawlCommand context url maxPages depth
    let handleWebScrapeCommandWrapper (context: CommandContext) (url: string) (selector: string option) : Async<Action> = 
        handleWebScrapeCommand context url selector
    let handleWebExtractLinksCommandWrapper (context: CommandContext) (url: string) (filter: string option) : Async<Action> = 
        handleWebExtractLinksCommand context url filter
    let handleWebDownloadCommandWrapper (context: CommandContext) (url: string) (destination: string option) : Async<Action> = 
        handleWebDownloadCommand context url destination



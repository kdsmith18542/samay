namespace Samay.Brain

open System
open System.IO
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.VectorIndex
open Samay.Brain.MemoryRetrieval
open Samay.Brain.Learning

module BrainConsultation =
    
    /// Default context assembly strategy for VRAM-efficient operation
    let defaultContextStrategy = {
        PrioritizeRecent = true
        MaxHistoryEntries = 5
        MaxProjectEntries = 8
        MaxVectorMatches = 4
        MinRelevanceScore = 0.3
    }

    /// Optimized context strategy for smaller token windows
    let smallContextStrategy = {
        PrioritizeRecent = true
        MaxHistoryEntries = 3
        MaxProjectEntries = 5
        MaxVectorMatches = 2
        MinRelevanceScore = 0.4
    }

    /// Builds history context within token limit
    let private buildHistoryContext (history: ConversationEntry list) (maxTokens: int) : string =
        let header = "Recent Relevant Conversations:"
        let rec loop entries acc tokens =
            match entries with
            | [] -> acc, tokens
            | (entry : ConversationEntry) :: rest ->
                let entryText = $"- Q: {entry.Query}\n  A: {entry.Response}"
                let entryTokens = estimateTokenCount entryText
                if tokens + entryTokens <= maxTokens then
                    loop rest (entryText :: acc) (tokens + entryTokens)
                else
                    acc, tokens
        let acc, _ = loop history [header] (estimateTokenCount header)
        if List.length acc > 1 then acc |> List.rev |> String.concat "\n" else ""

    /// Builds project context within token limit
    let private buildProjectContext (project: ProjectIndexEntry list) (maxTokens: int) : string =
        let header = "Relevant Project Context:"
        let rec loop entries acc tokens =
            match entries with
            | [] -> acc, tokens
            | entry :: rest ->
                let entryText = $"- {entry.SymbolType} {entry.SymbolName} in {entry.FilePath}\n  {entry.Summary}"
                let entryTokens = estimateTokenCount entryText
                if tokens + entryTokens <= maxTokens then
                    loop rest (entryText :: acc) (tokens + entryTokens)
                else
                    acc, tokens
        let acc, _ = loop project [header] (estimateTokenCount header)
        if List.length acc > 1 then acc |> List.rev |> String.concat "\n" else ""

    /// Builds semantic context within token limit
    let private buildSemanticContext (matches: VectorMatch list) (maxTokens: int) : string =
        let header = "Semantic Matches:"
        let rec loop entries acc tokens =
            match entries with
            | [] -> acc, tokens
            | (m: VectorMatch) :: rest ->
                let entryText = $"- {m.Content} (similarity: {m.Similarity:F2})"
                let entryTokens = estimateTokenCount entryText
                if tokens + entryTokens <= maxTokens then
                    loop rest (entryText :: acc) (tokens + entryTokens)
                else
                    acc, tokens
        let acc, _ = loop matches [header] (estimateTokenCount header)
        if List.length acc > 1 then acc |> List.rev |> String.concat "\n" else ""

    /// Intelligently truncates context to fit token limit while preserving most important information
    let private truncateContextIntelligently (context: EnrichedContext) (maxTokens: int) : string =
        let mutable tokenBudget = maxTokens
        let mutable contextParts = []
        
        // Always include the query and intent (highest priority)
        let queryPart = $"Query: {context.Query}\nIntent: {context.Intent}"
        let queryTokens = estimateTokenCount queryPart
        contextParts <- queryPart :: contextParts
        tokenBudget <- tokenBudget - queryTokens
        
        // Allocate remaining tokens proportionally
        let historyTokens = tokenBudget / 3
        let projectTokens = tokenBudget / 3
        let semanticTokens = tokenBudget / 3
        
        // Add history context
        if not context.RelevantHistory.IsEmpty && historyTokens > 0 then
            let historyPart = buildHistoryContext context.RelevantHistory historyTokens
            if historyPart.Length > 0 then
                contextParts <- historyPart :: contextParts
        
        // Add project context
        if not context.ProjectContext.IsEmpty && projectTokens > 0 then
            let projectPart = buildProjectContext context.ProjectContext projectTokens
            if projectPart.Length > 0 then
                contextParts <- projectPart :: contextParts
        
        // Add semantic context
        if not context.SemanticMatches.IsEmpty && semanticTokens > 0 then
            let semanticPart = buildSemanticContext context.SemanticMatches semanticTokens
            if semanticPart.Length > 0 then
                contextParts <- semanticPart :: contextParts
        
        contextParts |> List.rev |> String.concat "\n\n"

    /// Main brain consultation function - provides enriched context for LLM
    let consultBrain (config: AppConfig) (logger: ILogger) (vectorIndexManager: VectorIndex.VectorIndexManager) (request: ConsultationRequest) : Async<Result<ConsultationResult, string>> =
        async {
            try
                let startTime = DateTime.UtcNow
                
                // Get connection string
                let connectionString = $"Data Source={config.DbFilePath}"
                
                // Determine context strategy based on available tokens
                let strategy = 
                    if request.MaxTokens <= 2048 then smallContextStrategy
                    else defaultContextStrategy
                
                // Step 1: Analyze query intent
                let intent = analyzeQueryIntent request.Query
                
                // Step 2: Retrieve relevant conversation history
                let! relevantHistory = async {
                    return getRelevantConversationHistory connectionString request.Query strategy.MaxHistoryEntries
                }
                
                // Step 3: Retrieve relevant project context
                let projectContext = 
                    match request.Context.ProjectId with
                    | Some projectId -> getRelevantProjectContext connectionString request.Query (Some projectId) strategy.MaxProjectEntries
                    | None -> []
                
                // Step 4: Get semantic matches using vector similarity search
                let! semanticMatches = getSemanticMatches vectorIndexManager request.Query strategy.MaxVectorMatches strategy.MinRelevanceScore None
                
                // Step 5: Get user preferences
                let userPreferences = getRelevantUserPreferences connectionString intent |> List.map (fun p -> p.Value) |> String.concat ", "
                
                // Step 6: Assemble enriched context
                let enrichedContext = {
                    Query = request.Query
                    Intent = intent
                    RelevantHistory = relevantHistory
                    ProjectContext = projectContext
                    SemanticMatches = semanticMatches
                    TokenCount = 0 // Will be calculated next
                    AssemblyStrategy = {
                        PrioritizeRecent = true
                        MaxHistoryEntries = 10
                        MaxProjectEntries = 20
                        MaxVectorMatches = 15
                        MinRelevanceScore = 0.7
                    }
                    AssembledContext = ""  // Will be assembled from context
                }
                
                // Step 7: Calculate token count and adjust if necessary
                let contextSummary = assembleContextSummary enrichedContext
                let tokenCount = estimateTokenCount contextSummary
                
                let finalContext = { enrichedContext with TokenCount = tokenCount }
                
                // Log the consultation
                let elapsedTime = DateTime.UtcNow - startTime
                logger.LogInformation($"Brain consultation for '{request.Query}' completed in {elapsedTime.TotalMilliseconds:F0}ms with {tokenCount} tokens")
                
                return Ok {
                    Context = finalContext
                    RequiresModelConsultation = true
                    RecommendedAction = None
                    ConfidenceScore = 0.8
                    EnrichedContext = finalContext
                    RelevantUserPreferences = userPreferences
                    TokensUsed = tokenCount
                }
            with
            | ex -> 
                logger.Log($"Error in brain consultation: {ex.Message}")
                return Error $"Brain consultation failed: {ex.Message}"
        }

    /// Prepares context for LLM by assembling and truncating as needed
    let prepareContextForLLM (enrichedContext: EnrichedContext) (maxTokens: int) : string =
        let fullContext = assembleContextSummary enrichedContext
        
        if enrichedContext.TokenCount <= maxTokens then
            fullContext
        else
            // Truncate context intelligently
            truncateContextIntelligently enrichedContext maxTokens

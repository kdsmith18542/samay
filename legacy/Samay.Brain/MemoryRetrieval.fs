namespace Samay.Brain

open System
open Microsoft.Data.Sqlite
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.VectorIndex

module MemoryRetrieval =
    
    /// Context ranking algorithm for optimal selection - sorts by relevance score
    let rankContextRelevance (entries: 'T list) (query: string) (scoreFunc: 'T -> string -> float) : ('T * float) list =
        let queryTokens = query.ToLower().Split([|' '; '\t'; '\n'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        if queryTokens.IsEmpty then
            entries |> List.map (fun entry -> entry, 0.0)
        else
            entries
            |> List.map (fun entry -> 
                let score = scoreFunc entry query
                (entry, score))
            |> List.sortByDescending snd

    /// Scores conversation entry relevance based on keyword overlap and recency
    let private scoreConversationRelevance (entry: ConversationEntry) (query: string) : float =
        let queryTokens = query.ToLower().Split([|' '; '\t'; '\n'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let entryTokens = (entry.Query + " " + entry.Response).ToLower().Split([|' '; '\t'; '\n'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let intersection = Set.intersect queryTokens entryTokens
        let keywordScore = float intersection.Count / float queryTokens.Count
        
        // Add recency bonus (more recent = higher score)
        let hoursSinceEntry = (DateTimeOffset.UtcNow - entry.Timestamp).TotalHours
        let recencyScore = if hoursSinceEntry < 24.0 then 0.2 else if hoursSinceEntry < 168.0 then 0.1 else 0.0
        
        // Add effectiveness bonus if available
        let effectivenessScore = 
            match entry.EffectivenessScore with
            | Some score -> score * 0.3
            | None -> 0.0
        
        keywordScore + recencyScore + effectivenessScore

    /// Scores project index entry relevance based on symbol matching and summary relevance
    let private scoreProjectIndexRelevance (entry: ProjectIndexEntry) (query: string) : float =
        let queryTokens = query.ToLower().Split([|' '; '\t'; '\n'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let symbolTokens = entry.SymbolName.ToLower().Split([|'_'; '.'; ':'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let summaryTokens = entry.Summary.ToLower().Split([|' '; '\t'; '\n'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        
        // Symbol name exact/partial matching (highest weight)
        let symbolScore = 
            let symbolIntersection = Set.intersect queryTokens symbolTokens
            if symbolIntersection.Count > 0 then
                float symbolIntersection.Count / float queryTokens.Count * 0.6
            else 0.0
        
        // Summary content matching
        let summaryScore = 
            let summaryIntersection = Set.intersect queryTokens summaryTokens
            float summaryIntersection.Count / float queryTokens.Count * 0.3
        
        // Symbol type relevance bonus
        let typeScore = 
            if queryTokens |> Set.contains (entry.SymbolType.ToLower()) then 0.1 else 0.0
        
        symbolScore + summaryScore + typeScore

    /// Enhanced conversation history search with optimized queries and relevance ranking
    let searchConversationHistory (query: string) (context: AppConfig) : Async<ConversationEntry list> =
        async {
            let startTime = System.Diagnostics.Stopwatch.StartNew()
            try
                use connection = new SqliteConnection(context.DbConnectionString)
                connection.Open()
                
                // Optimized query with indexed columns and limited results for sub-100ms performance
                let sql = """
                    SELECT Id, Content, Timestamp, Role, QualityRating
                    FROM Interactions 
                    WHERE (Role = 'user' OR Role = 'assistant')
                    AND Timestamp > datetime('now', '-30 days')
                    ORDER BY Timestamp DESC 
                    LIMIT 50
                """
                
                use command = new SqliteCommand(sql, connection)
                use reader = command.ExecuteReader()
                let mutable entries = []
                
                while reader.Read() do
                    let entry = {
                        Id = reader.GetInt32(0).ToString()
                        Query = if reader.IsDBNull(1) then "" else reader.GetString(1)
                        Response = ""  // This will be populated by looking up paired records
                        Timestamp = DateTimeOffset.Parse(reader.GetString(2))
                        EffectivenessScore = if reader.IsDBNull(4) then None else Some(float(reader.GetInt32(4)))
                        Context = ""  // Not stored in this table
                    }
                    entries <- entry :: entries
                
                // Apply ranking algorithm
                let rankedEntries = rankContextRelevance entries query scoreConversationRelevance
                let result = 
                    rankedEntries
                    |> List.take (min 10 rankedEntries.Length)  // Limit to top 10
                    |> List.map fst
                    |> List.rev // Return in chronological order
                
                startTime.Stop()
                if startTime.ElapsedMilliseconds > 100L then
                    printfn "[WARN] searchConversationHistory took %dms (target: <100ms)" startTime.ElapsedMilliseconds
                
                return result
                
            with
            | ex -> 
                startTime.Stop()
                printfn "Error retrieving conversation history: %s" ex.Message
                return []
        }

    /// Enhanced project index search with symbol and dependency awareness
    let searchProjectIndex (query: string) (context: AppConfig) : Async<ProjectIndexEntry list> =
        async {
            let startTime = System.Diagnostics.Stopwatch.StartNew()
            try
                use connection = new SqliteConnection(context.DbConnectionString)
                connection.Open()
                
                // Enhanced query with symbol dependency awareness, optimized for performance
                let sql = """
                    SELECT ProjectId, FilePath, SymbolName, SymbolType, LineNumber, Summary, EmbeddingId, Timestamp
                    FROM ProjectIndexEntries 
                    WHERE (Summary LIKE @query OR SymbolName LIKE @query OR SymbolType LIKE @queryType)
                    AND Timestamp > datetime('now', '-90 days')
                    ORDER BY 
                        CASE 
                            WHEN SymbolName LIKE @query THEN 1 
                            WHEN SymbolType LIKE @queryType THEN 2 
                            ELSE 3 
                        END,
                        Timestamp DESC 
                    LIMIT 100
                """
                
                use command = new SqliteCommand(sql, connection)
                let queryParam = "%" + query + "%"
                let queryTypeParam = "%" + query.ToLower() + "%"
                command.Parameters.AddWithValue("@query", queryParam) |> ignore
                command.Parameters.AddWithValue("@queryType", queryTypeParam) |> ignore
                
                use reader = command.ExecuteReader()
                let mutable entries = []
                
                while reader.Read() do
                    let entry = {
                        ProjectId = reader.GetString(0)
                        FilePath = reader.GetString(1)
                        SymbolName = reader.GetString(2)
                        SymbolType = reader.GetString(3)
                        LineNumber = reader.GetInt32(4)
                        Summary = reader.GetString(5)
                        EmbeddingId = reader.GetString(6)
                        Timestamp = DateTimeOffset.Parse(reader.GetString(7))
                    }
                    entries <- entry :: entries
                
                // Apply ranking algorithm for optimal selection
                let rankedEntries = rankContextRelevance entries query scoreProjectIndexRelevance
                let result = 
                    rankedEntries
                    |> List.take (min 20 rankedEntries.Length)  // Limit to top 20 most relevant
                    |> List.map fst
                
                startTime.Stop()
                if startTime.ElapsedMilliseconds > 100L then
                    printfn "[WARN] searchProjectIndex took %dms (target: <100ms)" startTime.ElapsedMilliseconds
                
                return result
                
            with
            | ex -> 
                startTime.Stop()
                printfn "Error retrieving project context: %s" ex.Message
                return []
        }

    /// Enhanced vector search with ChromaDB integration
    let vectorSearch (query: string) (context: AppConfig) : Async<VectorMatch list> =
        async {
            let startTime = System.Diagnostics.Stopwatch.StartNew()
            let vectorIndexManager = VectorIndex.createVectorIndexManager context
            try
                let! result = VectorIndex.query vectorIndexManager query 15 Map.empty
                match result with
                | Ok chromaResult ->
                    let docs =
                        match chromaResult.Documents with
                        | hd :: _ -> hd
                        | [] -> []
                    let dists =
                        match chromaResult.Distances with
                        | hd :: _ -> hd
                        | [] -> []
                    let metas =
                        match chromaResult.Metadatas with
                        | Some (hd :: _) -> hd
                        | _ -> []
                    
                    // Ensure all lists have the same length - take minimum to avoid zip3 errors
                    let minLength = min (min docs.Length dists.Length) metas.Length
                    let docs = docs |> List.take minLength
                    let dists = dists |> List.take minLength  
                    let metas = metas |> List.take minLength
                    
                    let zipped = 
                        if minLength > 0 then 
                            List.zip3 docs dists metas
                        else 
                            []
                    let matches =
                        zipped
                        |> List.mapi (fun i (doc, dist, meta) ->
                            let similarity = 1.0 - dist
                            let id =
                                match Map.tryFind "id" meta with
                                | Some (:? string as s) -> s
                                | _ -> string i
                            let source =
                                match Map.tryFind "type" meta with
                                | Some (:? string as s) -> s
                                | _ -> "unknown"
                            let metaStrMap =
                                meta
                                |> Map.toList
                                |> List.choose (fun (k, v) ->
                                    match v with
                                    | :? string as s -> Some (k, s)
                                    | :? int as i -> Some (k, string i)
                                    | :? float as f -> Some (k, string f)
                                    | :? bool as b -> Some (k, string b)
                                    | _ -> None)
                                |> Map.ofList
                            {
                                Id = id
                                Content = doc
                                Similarity = similarity
                                Source = source
                                Metadata = metaStrMap
                            }
                        )
                        |> List.filter (fun m -> m.Similarity >= 0.3)  // Filter by minimum relevance
                        |> List.sortByDescending (fun m -> m.Similarity)
                        |> List.truncate 10  // Limit to top 10 most similar
                    
                    startTime.Stop()
                    if startTime.ElapsedMilliseconds > 100L then
                        printfn "[WARN] vectorSearch took %dms (target: <100ms)" startTime.ElapsedMilliseconds
                    
                    return matches
                | Error err ->
                    startTime.Stop()
                    printfn "Vector search error: %s" err
                    return []
            finally
                VectorIndex.dispose vectorIndexManager
        }

    /// Legacy function - for backward compatibility
    let getRelevantConversationHistory (connectionString: string) (query: string) (maxEntries: int) : ConversationEntry list =
        // Create a minimal AppConfig for the legacy call
        let legacyConfig : AppConfig = {
            DbFilePath = "samay_brain.sqlite"
            DbConnectionString = $"Data Source={connectionString}"
            ChromaDbUrl = "http://localhost:8000"
            EmbeddingServiceUrl = "http://localhost:8001/embed"
            LocalLlmUrl = "http://localhost:8080/v1"
            LocalLlmApiKey = None
            GitLabApiUrl = "https://gitlab.com/api/v4"
            GitLabApiToken = ""
        }
        searchConversationHistory query legacyConfig |> Async.RunSynchronously |> List.take (min maxEntries 50)

    /// Legacy function - for backward compatibility
    let getRelevantProjectContext (connectionString: string) (query: string) (projectId: string option) (maxEntries: int) : ProjectIndexEntry list =
        // Create a minimal AppConfig for the legacy call
        let legacyConfig : AppConfig = {
            DbFilePath = connectionString.Replace("Data Source=", "")
            DbConnectionString = connectionString
            ChromaDbUrl = "http://localhost:8000"
            EmbeddingServiceUrl = "http://localhost:8003/embed"
            LocalLlmUrl = "http://localhost:8080/v1"
            LocalLlmApiKey = None
            GitLabApiUrl = "https://gitlab.com/api/v4"
            GitLabApiToken = ""
        }
        let results = searchProjectIndex query legacyConfig |> Async.RunSynchronously
        let actualMax = min maxEntries (List.length results)
        results |> List.take actualMax

    /// Retrieves semantic matches using vector similarity (ChromaDB integration)
    let getSemanticMatches 
        (vectorIndexManager: VectorIndex.VectorIndexManager) 
        (query: string) 
        (maxMatches: int) 
        (minSimilarity: float) 
        (projectId: string option) : Async<VectorMatch list> =
        async {
            let! result =
                match projectId with
                | Some pid -> VectorIndex.querySemanticContext vectorIndexManager query pid maxMatches
                | None -> VectorIndex.query vectorIndexManager query maxMatches Map.empty
            match result with
            | Ok chromaResult ->
                let docs =
                    match chromaResult.Documents with
                    | hd :: _ -> hd
                    | [] -> []
                let dists =
                    match chromaResult.Distances with
                    | hd :: _ -> hd
                    | [] -> []
                let metas =
                    match chromaResult.Metadatas with
                    | Some (hd :: _) -> hd
                    | _ -> []
                
                // Ensure all lists have the same length - take minimum to avoid zip3 errors
                let minLength = min (min docs.Length dists.Length) metas.Length
                let docs = docs |> List.take minLength
                let dists = dists |> List.take minLength  
                let metas = metas |> List.take minLength
                
                let zipped = 
                    if minLength > 0 then 
                        List.zip3 docs dists metas
                    else 
                        []
                let matches =
                    zipped
                    |> List.mapi (fun i (doc, dist, meta) ->
                        let similarity = 1.0 - dist
                        let id =
                            match Map.tryFind "id" meta with
                            | Some (:? string as s) -> s
                            | _ -> string i
                        let source =
                            match Map.tryFind "type" meta with
                            | Some (:? string as s) -> s
                            | _ -> "unknown"
                        let metaStrMap =
                            meta
                            |> Map.toList
                            |> List.choose (fun (k, v) ->
                                match v with
                                | :? string as s -> Some (k, s)
                                | :? int as i -> Some (k, string i)
                                | :? float as f -> Some (k, string f)
                                | :? bool as b -> Some (k, string b)
                                | _ -> None)
                                |> Map.ofList
                        {
                            Id = id
                            Content = doc
                            Similarity = similarity
                            Source = source
                            Metadata = metaStrMap
                        }
                    )
                    |> List.filter (fun m -> m.Similarity >= minSimilarity)
                    |> List.sortByDescending (fun m -> m.Similarity)
                    |> List.truncate maxMatches
                return matches
            | Error err ->
                printfn "Vector search error: %s" err
                return []
        }

    /// Analyzes query to determine user intent
    let analyzeQueryIntent (query: string) : QueryIntent =
        let queryLower = query.ToLower()
        
        if queryLower.Contains("analyze") || queryLower.Contains("explain") || queryLower.Contains("what does") then
            let language = 
                if queryLower.Contains("f#") || queryLower.Contains("fsharp") then "F#"
                elif queryLower.Contains("c#") || queryLower.Contains("csharp") then "C#"
                elif queryLower.Contains("javascript") || queryLower.Contains("js") then "JavaScript"
                elif queryLower.Contains("python") || queryLower.Contains("py") then "Python"
                else "unknown"
            CodeAnalysis(language, "project")
        elif queryLower.Contains("create") || queryLower.Contains("generate") || queryLower.Contains("write") then
            let targetType = 
                if queryLower.Contains("function") then "function"
                elif queryLower.Contains("class") then "class"
                elif queryLower.Contains("module") then "module"
                elif queryLower.Contains("test") then "test"
                else "code"
            CodeGeneration(targetType)
        elif queryLower.Contains("find") || queryLower.Contains("locate") || queryLower.Contains("where") then
            ProjectNavigation(None)
        elif queryLower.Contains("learn") || queryLower.Contains("teach") || queryLower.Contains("understand") then
            Learning(query)
        elif queryLower.Contains("error") || queryLower.Contains("bug") || queryLower.Contains("debug") || queryLower.Contains("fix") then
            let errorType = 
                if queryLower.Contains("compile") then Some("compilation")
                elif queryLower.Contains("runtime") then Some("runtime")
                elif queryLower.Contains("syntax") then Some("syntax")
                else None
            Debugging(errorType)
        else
            General

    /// Retrieves user preferences relevant to the current query
    let getRelevantUserPreferences (connectionString: string) (intent: QueryIntent) : UserPreference list =
        try
            use connection = new SqliteConnection(connectionString)
            connection.Open()
            
            // Enhanced preference retrieval based on query intent
            let sql = """
                SELECT PreferenceType, Value, Confidence, LastUpdated
                FROM UserPreferences 
                WHERE Confidence > 0.3
                ORDER BY Confidence DESC, LastUpdated DESC
                LIMIT 15
            """
            
            use command = new SqliteCommand(sql, connection)
            use reader = command.ExecuteReader()
            let mutable preferences = []
            
            while reader.Read() do
                let preferenceTypeStr = reader.GetString(0)
                let value = reader.GetString(1)
                let confidence = reader.GetDouble(2)
                let lastUpdated = DateTime.Parse(reader.GetString(3))
                
                // Proper preference type mapping based on stored string
                let preferenceType = 
                    if preferenceTypeStr.StartsWith("coding_style_") then
                        let aspect = preferenceTypeStr.Substring(13)
                        CodingStyle(aspect)
                    elif preferenceTypeStr.StartsWith("framework_") then
                        let domain = preferenceTypeStr.Substring(10)
                        FrameworkPreference(domain)
                    elif preferenceTypeStr.StartsWith("response_format_") then
                        let context = preferenceTypeStr.Substring(16)
                        ResponseFormat(context)
                    elif preferenceTypeStr.StartsWith("context_") then
                        let queryType = preferenceTypeStr.Substring(8)
                        ContextPreference(queryType)
                    else
                        ContextPreference("general")
                
                let preference = {
                    PreferenceType = preferenceType
                    Value = value
                    Confidence = confidence
                    LastUpdated = lastUpdated
                }
                preferences <- preference :: preferences
            
            let allPreferences = List.rev preferences
            
            // Filter preferences based on query intent for relevance
            let relevantPreferences = 
                match intent with
                | CodeAnalysis(language, _) ->
                    allPreferences |> List.filter (fun p ->
                        match p.PreferenceType with
                        | CodingStyle aspect -> 
                            aspect = "general" || aspect = language.ToLower() || aspect = "formatting"
                        | FrameworkPreference domain -> 
                            domain = "general" || domain = language.ToLower()
                        | _ -> true)
                | CodeGeneration targetType ->
                    allPreferences |> List.filter (fun p ->
                        match p.PreferenceType with
                        | CodingStyle aspect -> 
                            aspect = "general" || aspect = "naming" || aspect = "structure"
                        | ResponseFormat context -> 
                            context = "general" || context = "code"
                        | _ -> true)
                | Debugging _ ->
                    allPreferences |> List.filter (fun p ->
                        match p.PreferenceType with
                        | CodingStyle aspect -> 
                            aspect = "general" || aspect = "error_handling"
                        | _ -> true)
                | _ -> allPreferences
            
            // Return top 10 most relevant preferences
            relevantPreferences |> List.take (min 10 relevantPreferences.Length)
            
        with
        | ex -> 
            printfn "Error retrieving user preferences: %s" ex.Message
            []

    /// Calculates estimated token count for context (improved approximation)
    let estimateTokenCount (text: string) : int =
        if String.IsNullOrEmpty(text) then
            0
        else
            // Improved token estimation based on content type
            let words = text.Split([|' '; '\t'; '\n'; '\r'|], StringSplitOptions.RemoveEmptyEntries)
            let wordCount = words.Length
            
            // Different estimation strategies based on content characteristics
            let avgCharsPerWord = float text.Length / float (max 1 wordCount)
            
            if avgCharsPerWord > 8.0 then
                // Code or technical content - more tokens per word
                int (float wordCount * 2.0)
            elif avgCharsPerWord > 6.0 then
                // Mixed content
                int (float wordCount * 1.5)
            else
                // Natural language - standard estimation
                int (float wordCount * 1.2)

    /// Truncates context to fit within token limit
    let truncateContext (context: string) (maxTokens: int) : string =
        let maxChars = maxTokens * 4 // Rough approximation
        if context.Length <= maxChars then
            context
        else
            context.Substring(0, maxChars - 3) + "..."

    /// Gets recent chat history (last 2-3 exchanges) for immediate context
    let getRecentChatHistory (connectionString: string) (maxExchanges: int) : ConversationEntry list =
        try
            use connection = new SqliteConnection(connectionString)
            connection.Open()
            
            // Get recent interactions in chronological order
            let sql = """
                SELECT Id, Content, Timestamp, Role, QualityRating
                FROM Interactions 
                WHERE (Role = 'user' OR Role = 'assistant')
                ORDER BY Timestamp DESC 
                LIMIT @limit
            """
            
            use command = new SqliteCommand(sql, connection)
            command.Parameters.AddWithValue("@limit", maxExchanges * 2) |> ignore
            
            use reader = command.ExecuteReader()
            let mutable entries = []
            
            while reader.Read() do
                let entry = {
                    Id = reader.GetInt32(0).ToString()
                    Query = if reader.IsDBNull(1) then "" else reader.GetString(1)
                    Response = ""  // Will be populated by pairing user/assistant messages
                    Timestamp = DateTimeOffset.Parse(reader.GetString(2))
                    EffectivenessScore = if reader.IsDBNull(4) then None else Some(float(reader.GetInt32(4)))
                    Context = ""
                }
                let role = reader.GetString(3)
                entries <- (entry, role) :: entries
            
            // Pair user/assistant messages and return in chronological order
            let pairedEntries = 
                entries 
                |> List.rev
                |> List.chunkBySize 2
                |> List.choose (fun chunk ->
                    match chunk with
                    | [(userEntry, "user"); (assistantEntry, "assistant")] ->
                        Some { userEntry with Response = assistantEntry.Query }
                    | [(assistantEntry, "assistant"); (userEntry, "user")] ->
                        Some { userEntry with Response = assistantEntry.Query }
                    | _ -> None)
                |> List.take maxExchanges
            
            pairedEntries
            
        with
        | ex -> 
            printfn "Error retrieving recent chat history: %s" ex.Message
            []

    /// Constructs hybrid context using truncated recent history + semantic search
    let constructHybridContext 
        (connectionString: string) 
        (query: string) 
        (maxRecentExchanges: int) 
        (maxSemanticMatches: int) 
        (maxTokens: int) : Async<string> =
        async {
            try
                // 1. Get recent chat history (truncated)
                let recentHistory = getRecentChatHistory connectionString maxRecentExchanges
                
                // 2. Get semantic matches from vector search
                let config = {
                    DbFilePath = "samay_brain.sqlite"
                    DbConnectionString = connectionString
                    ChromaDbUrl = "http://localhost:8000"
                    EmbeddingServiceUrl = "http://localhost:8001/embed"
                    LocalLlmUrl = "http://localhost:8080/v1"
                    LocalLlmApiKey = None
                    GitLabApiUrl = "https://gitlab.com/api/v4"
                    GitLabApiToken = ""
                }
                let! semanticMatches = vectorSearch query config
                let topSemanticMatches = semanticMatches |> List.take maxSemanticMatches
                
                // 3. Get user preferences
                let intent = analyzeQueryIntent query
                let userPreferences = getRelevantUserPreferences connectionString intent
                
                // 4. Construct context summary
                let mutable contextParts = []
                
                // Add recent history
                if not recentHistory.IsEmpty then
                    let recentContext = 
                        recentHistory
                        |> List.map (fun entry -> $"Recent: Q: {entry.Query}\nA: {entry.Response}")
                        |> String.concat "\n"
                    contextParts <- recentContext :: contextParts
                
                // Add semantic matches
                if not topSemanticMatches.IsEmpty then
                    let semanticContext = 
                        topSemanticMatches
                        |> List.map (fun vectorMatch -> $"Relevant: {vectorMatch.Content} (similarity: {vectorMatch.Similarity:F2})")
                        |> String.concat "\n"
                    contextParts <- semanticContext :: contextParts
                
                // Add user preferences
                if not userPreferences.IsEmpty then
                    let preferenceContext = 
                        userPreferences
                        |> List.map (fun pref -> 
                            match pref.PreferenceType with
                            | CodingStyle aspect -> $"Preference: {aspect} -> {pref.Value}"
                            | FrameworkPreference domain -> $"Framework: {domain} -> {pref.Value}"
                            | ResponseFormat context -> $"Format: {context} -> {pref.Value}"
                            | ContextPreference queryType -> $"Context: {queryType} -> {pref.Value}")
                        |> String.concat "\n"
                    contextParts <- preferenceContext :: contextParts
                
                // 5. Combine and truncate to fit token limit
                let fullContext = contextParts |> List.rev |> String.concat "\n\n"
                let estimatedTokens = estimateTokenCount fullContext
                
                if estimatedTokens <= maxTokens then
                    return fullContext
                else
                    // Truncate intelligently - prioritize recent history and user preferences
                    let maxChars = maxTokens * 4
                    let truncatedContext = truncateContext fullContext maxTokens
                    return truncatedContext
                    
            with
            | ex -> 
                printfn "Error constructing hybrid context: %s" ex.Message
                return ""
        }

    /// Enhanced context assembly with hybrid approach
    let assembleContextSummary (enrichedContext: EnrichedContext) : string =
        let mutable summary = []
        
        // Add query intent
        summary <- $"Query Intent: {enrichedContext.Intent}" :: summary
        
        // Add relevant history (truncated recent + semantic)
        if not enrichedContext.RelevantHistory.IsEmpty then
            summary <- "Recent Relevant Conversations:" :: summary
            for entry in enrichedContext.RelevantHistory do
                summary <- $"- Q: {entry.Query}" :: summary
                summary <- $"  A: {entry.Response}" :: summary
        
        // Add project context
        if not enrichedContext.ProjectContext.IsEmpty then
            summary <- "Relevant Project Context:" :: summary
            for entry in enrichedContext.ProjectContext do
                summary <- $"- {entry.SymbolType} {entry.SymbolName} in {entry.FilePath}" :: summary
                summary <- $"  {entry.Summary}" :: summary
        
        // Add semantic matches
        if not enrichedContext.SemanticMatches.IsEmpty then
            summary <- "Semantic Matches:" :: summary
            for m in enrichedContext.SemanticMatches do
                summary <- $"- {m.Content} (similarity: {m.Similarity:F2})" :: summary
        
        summary |> List.rev |> String.concat "\n"
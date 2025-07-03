namespace Samay.Brain

open System
open Microsoft.Data.Sqlite
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.Database

module Learning =
    
    /// Serializes preference type for database storage
    let private serializePreferenceType (preferenceType: PreferenceType) : string =
        match preferenceType with
        | CodingStyle aspect -> $"coding_style_{aspect}"
        | FrameworkPreference domain -> $"framework_{domain}"
        | ResponseFormat context -> $"response_format_{context}"
        | ContextPreference queryType -> $"context_{queryType}"
        
    /// Analyzes interaction context to extract user preferences
    let private analyzePreferences (context: EnrichedContext) (effectivenessScore: float) : UserPreference list =
        let mutable preferences = []
        let confidence = min (effectivenessScore + 0.2) 1.0 // Boost confidence slightly for good interactions
        
        match context.Intent with
        | CodeGeneration targetType when effectivenessScore > 0.7 ->
            let preference = {
                PreferenceType = FrameworkPreference("code_generation")
                Value = targetType
                Confidence = confidence
                LastUpdated = DateTime.UtcNow
            }
            preferences <- preference :: preferences
            
        | CodeAnalysis (language, scope) when effectivenessScore > 0.7 ->
            let preference = {
                PreferenceType = CodingStyle(language)
                Value = scope
                Confidence = confidence
                LastUpdated = DateTime.UtcNow
            }
            preferences <- preference :: preferences
            
        | _ -> ()
        
        // Analyze response format preferences
        if context.AssemblyStrategy.PrioritizeRecent && effectivenessScore > 0.7 then
            let preference = {
                PreferenceType = ContextPreference("history_priority")
                Value = "recent"
                Confidence = confidence
                LastUpdated = DateTime.UtcNow
            }
            preferences <- preference :: preferences
        
        preferences
    
    /// Records user feedback for an interaction
    let recordUserFeedback (connectionString: string) (interactionId: string) (feedback: FeedbackType) : unit =
        async {
            try
                use connection = new SqliteConnection(connectionString)
                connection.Open()
                
                let (feedbackValue, numericRating) = 
                    match feedback with
                    | Positive -> ("positive", Some 4)
                    | Negative -> ("negative", Some 1)
                    | Neutral -> ("neutral", Some 3)
                    | Rating r -> ("rating", Some r)
                
                let sql = """
                    UPDATE Interactions 
                    SET QualityRating = @rating
                    WHERE Id = @interactionId
                """
                
                use command = new SqliteCommand(sql, connection)
                command.Parameters.AddWithValue("@interactionId", interactionId) |> ignore
                command.Parameters.AddWithValue("@rating", defaultArg numericRating 3) |> ignore
                
                command.ExecuteNonQuery() |> ignore
                
            with
            | ex -> 
                printfn "Error recording user feedback: %s" ex.Message
        } |> Async.RunSynchronously

    /// Updates user preferences in the database
    let updateUserPreferences (connectionString: string) (interactionId: string) (context: EnrichedContext) (effectivenessScore: float) : unit =
        async {
            try
                // Extract preferences from context analysis
                let preferences = analyzePreferences context effectivenessScore
                
                // Save each preference to database via Database module
                let appConfig = { 
                    DbConnectionString = connectionString
                    DbFilePath = connectionString.Replace("Data Source=", "")
                    ChromaDbUrl = "http://localhost:8000"
                    EmbeddingServiceUrl = "http://localhost:8001/embed"
                    LocalLlmUrl = "http://localhost:8080/v1"
                    LocalLlmApiKey = None
                    GitLabApiUrl = "https://gitlab.com/api/v4"
                    GitLabApiToken = ""
                }
                for preference in preferences do
                    Database.saveUserPreference appConfig "default_user" preference
                    
                printfn $"[LEARNING] Updated {preferences.Length} user preferences from interaction {interactionId}"
                
            with
            | ex -> 
                printfn "Error updating user preferences: %s" ex.Message
        } |> Async.RunSynchronously

    /// Calculates effectiveness score based on various metrics
    let calculateEffectivenessScore (context: EnrichedContext) (responseTime: TimeSpan) (userFeedback: FeedbackType option) : float =
        let mutable score = 0.5 // Base score
        
        // Context quality score (30% weight)
        let contextQuality = 
            let historyScore = if context.RelevantHistory.IsEmpty then 0.0 else 0.3
            let projectScore = if context.ProjectContext.IsEmpty then 0.0 else 0.4
            let semanticScore = if context.SemanticMatches.IsEmpty then 0.0 else 0.3
            historyScore + projectScore + semanticScore
        
        score <- score + (contextQuality * 0.3)
        
        // Response time score (20% weight)
        let timeScore = 
            if responseTime.TotalSeconds < 5.0 then 0.2
            elif responseTime.TotalSeconds < 15.0 then 0.1
            else 0.0
        
        score <- score + timeScore
        
        // User feedback score (50% weight)
        let feedbackScore = 
            match userFeedback with
            | Some Positive -> 0.5
            | Some (Rating r) when r >= 4 -> 0.4
            | Some (Rating r) when r >= 3 -> 0.2
            | Some (Rating r) -> -0.1  // covers all other rating values
            | Some Neutral -> 0.1
            | Some Negative -> -0.2
            | None -> 0.0
        
        score <- score + feedbackScore
        
        // Clamp between 0 and 1
        max 0.0 (min 1.0 score)

    /// Records an interaction with its context for learning
    let recordInteraction (connectionString: string) (record: InteractionRecord) : unit =
        async {
            try
                use connection = new SqliteConnection(connectionString)
                connection.Open()
                
                let sql = """
                    INSERT INTO Interactions 
                    (Id, Timestamp, ProjectId, Role, Content, QualityRating) 
                    VALUES (@id, @timestamp, @projectId, @role, @content, @rating)
                """
                
                use command = new SqliteCommand(sql, connection)
                command.Parameters.AddWithValue("@id", record.Id) |> ignore
                command.Parameters.AddWithValue("@timestamp", record.Timestamp.ToString("O")) |> ignore
                command.Parameters.AddWithValue("@projectId", "default") |> ignore
                command.Parameters.AddWithValue("@role", "user") |> ignore
                command.Parameters.AddWithValue("@content", record.Query) |> ignore
                command.Parameters.AddWithValue("@rating", defaultArg (record.UserFeedback) 3) |> ignore
                
                command.ExecuteNonQuery() |> ignore
                
                // Record the response as well
                let responseId = Guid.NewGuid().ToString()
                let responseSql = """
                    INSERT INTO Interactions 
                    (Id, Timestamp, ProjectId, Role, Content, QualityRating) 
                    VALUES (@id, @timestamp, @projectId, @role, @content, @rating)
                """
                
                use responseCommand = new SqliteCommand(responseSql, connection)
                responseCommand.Parameters.AddWithValue("@id", responseId) |> ignore
                responseCommand.Parameters.AddWithValue("@timestamp", record.Timestamp.ToString("O")) |> ignore
                responseCommand.Parameters.AddWithValue("@projectId", "default") |> ignore
                responseCommand.Parameters.AddWithValue("@role", "assistant") |> ignore
                responseCommand.Parameters.AddWithValue("@content", record.Response) |> ignore
                responseCommand.Parameters.AddWithValue("@rating", defaultArg (record.UserFeedback) 3) |> ignore
                
                responseCommand.ExecuteNonQuery() |> ignore
                
            with
            | ex -> 
                printfn "Error recording interaction: %s" ex.Message
        } |> Async.RunSynchronously

    /// Analyzes a list of interactions to identify patterns
    let private analyzePatterns (interactions: {| Role: string; Content: string; Rating: int; Timestamp: DateTimeOffset |} list) : string list =
        let mutable insights = []
        if interactions.Length > 0 then
            // Average rating analysis
            let avgRating = 
                interactions 
                |> List.map (fun i -> float i.Rating) 
                |> List.average
            if avgRating < 3.0 then
                insights <- "Recent interactions have below-average ratings. Consider improving response quality." :: insights
            elif avgRating > 4.0 then
                insights <- "Recent interactions have high ratings. Current approach is working well." :: insights
            // Query type analysis
            let codeQueries = 
                interactions 
                |> List.filter (fun i -> i.Role = "user" && (i.Content.ToLower().Contains("code") || i.Content.ToLower().Contains("function")))
                |> List.length
            if codeQueries > interactions.Length / 2 then
                insights <- "User frequently asks about code. Consider prioritizing code-related context." :: insights
            // Time pattern analysis
            let recentInteractions = 
                interactions 
                |> List.filter (fun i -> i.Timestamp > DateTimeOffset.UtcNow.AddHours(-24.0))
                |> List.length
            if recentInteractions > 10 then
                insights <- "High interaction volume in last 24 hours. User is actively engaged." :: insights
        insights

    /// Analyzes interaction patterns to suggest improvements
    let analyzeInteractionPatterns (connectionString: string) (lookbackDays: int) : string list =
        async {
            try
                use connection = new SqliteConnection(connectionString)
                connection.Open()
                
                let cutoffDate = DateTimeOffset.UtcNow.AddDays(-float lookbackDays)
                
                let sql = """
                    SELECT Role, Content, QualityRating, Timestamp
                    FROM Interactions 
                    WHERE Timestamp >= @cutoff
                    ORDER BY Timestamp DESC
                """
                
                use command = new SqliteCommand(sql, connection)
                command.Parameters.AddWithValue("@cutoff", cutoffDate.ToString("O")) |> ignore
                
                use reader = command.ExecuteReader()
                let mutable interactions = []
                
                while reader.Read() do
                    let interaction = {|
                        Role = reader.GetString(reader.GetOrdinal("Role"))
                        Content = reader.GetString(reader.GetOrdinal("Content"))
                        Rating = reader.GetInt32(reader.GetOrdinal("QualityRating"))
                        Timestamp = DateTimeOffset.Parse(reader.GetString(reader.GetOrdinal("Timestamp")))
                    |}
                    interactions <- interaction :: interactions
                
                // Analyze the interactions
                return analyzePatterns interactions
                
            with
            | ex -> 
                printfn "Error analyzing interaction patterns: %s" ex.Message
                return []
        } |> Async.RunSynchronously

    /// Gets learning insights for the current user
    let getLearningInsights (connectionString: string) : string list =
        analyzeInteractionPatterns connectionString 7 // Last 7 days

    /// Records feedback for an interaction
    let recordInteractionFeedback (config: AppConfig) (logger: ILogger) (feedback: InteractionFeedback) : Async<unit> =
        async {
            try
                let rating = if feedback.WasSuccessful then Some 4 else Some 2
                logger.LogInformation($"Recording interaction feedback for {feedback.InteractionId}, success: {feedback.WasSuccessful}")
                // Store the feedback in the database
                use connection = new SqliteConnection(config.DbConnectionString)
                connection.Open()
                let sql = """
                    INSERT INTO InteractionFeedback
                    (Id, UserId, SessionId, InteractionId, Command, Context, WasSuccessful, UserFeedback, LLMResponse, Timestamp)
                    VALUES (@id, @userId, @sessionId, @interactionId, @command, @context, @wasSuccessful, @userFeedback, @llmResponse, @timestamp)
                """
                use command = new SqliteCommand(sql, connection)
                command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString()) |> ignore
                command.Parameters.AddWithValue("@userId", feedback.UserId) |> ignore
                command.Parameters.AddWithValue("@sessionId", feedback.SessionId) |> ignore
                command.Parameters.AddWithValue("@interactionId", feedback.InteractionId) |> ignore
                command.Parameters.AddWithValue("@command", feedback.Command) |> ignore
                command.Parameters.AddWithValue("@context", feedback.Context) |> ignore
                command.Parameters.AddWithValue("@wasSuccessful", feedback.WasSuccessful) |> ignore
                command.Parameters.AddWithValue("@userFeedback", match feedback.UserFeedback with Some f -> f :> obj | None -> DBNull.Value :> obj) |> ignore
                command.Parameters.AddWithValue("@llmResponse", match feedback.LLMResponse with Some r -> r :> obj | None -> DBNull.Value :> obj) |> ignore
                command.Parameters.AddWithValue("@timestamp", feedback.Timestamp.ToString("o")) |> ignore
                command.ExecuteNonQuery() |> ignore
                // If we have user-provided feedback, update the quality rating
                match feedback.UserFeedback with
                | Some feedbackText when not (String.IsNullOrWhiteSpace(feedbackText)) ->
                    let userRating = 
                        if feedbackText.ToLower().Contains("good") || feedbackText.ToLower().Contains("great") then 5
                        elif feedbackText.ToLower().Contains("helpful") then 4
                        elif feedbackText.ToLower().Contains("bad") || feedbackText.ToLower().Contains("poor") then 1
                        else 3
                    let updateSql = """
                        UPDATE Interactions
                        SET QualityRating = @rating
                        WHERE Id = @interactionId
                    """
                    use updateCommand = new SqliteCommand(updateSql, connection)
                    updateCommand.Parameters.AddWithValue("@interactionId", feedback.InteractionId) |> ignore
                    updateCommand.Parameters.AddWithValue("@rating", userRating) |> ignore
                    updateCommand.ExecuteNonQuery() |> ignore
                | _ -> ()
            with
            | ex -> 
                logger.Log($"Error recording interaction feedback: {ex.Message}")
        }

    // ============================================================================
    // DETAILED-PLAN.MD REQUIRED FUNCTIONS
    // ============================================================================

    /// Learns from interaction patterns and extracts user preferences
    let learnFromInteraction (interaction: InteractionRecord) : Async<UserPreference list> =
        async {
            let startTime = System.Diagnostics.Stopwatch.StartNew()
            try
                let mutable learnedPreferences = []
                let effectivenessScore = defaultArg interaction.EffectivenessScore 0.5
                
                // Analyze query patterns and successful interactions
                match interaction.Context.Intent with
                | CodeAnalysis (language, scope) when effectivenessScore > 0.7 ->
                    // Learn coding style preferences
                    let preference = {
                        PreferenceType = CodingStyle(language)
                        Value = scope
                        Confidence = min (effectivenessScore + 0.1) 1.0
                        LastUpdated = DateTime.UtcNow
                    }
                    learnedPreferences <- preference :: learnedPreferences
                    
                | CodeGeneration targetType when effectivenessScore > 0.7 ->
                    // Learn framework preferences
                    let preference = {
                        PreferenceType = FrameworkPreference("generation")
                        Value = targetType
                        Confidence = min (effectivenessScore + 0.1) 1.0
                        LastUpdated = DateTime.UtcNow
                    }
                    learnedPreferences <- preference :: learnedPreferences
                    
                | _ -> ()
                
                // Learn response format preferences from successful interactions
                if effectivenessScore > 0.8 then
                    if interaction.Response.Contains("```") then
                        let preference = {
                            PreferenceType = ResponseFormat("code_examples")
                            Value = "include_code_blocks"
                            Confidence = effectivenessScore
                            LastUpdated = DateTime.UtcNow
                        }
                        learnedPreferences <- preference :: learnedPreferences
                    
                    if interaction.Response.Length > 500 then
                        let preference = {
                            PreferenceType = ResponseFormat("detail_level")
                            Value = "detailed"
                            Confidence = effectivenessScore
                            LastUpdated = DateTime.UtcNow
                        }
                        learnedPreferences <- preference :: learnedPreferences
                
                // Learn context preferences from effective contexts
                if effectivenessScore > 0.75 then
                    let strategy = interaction.Context.AssemblyStrategy
                    if strategy.PrioritizeRecent then
                        let preference = {
                            PreferenceType = ContextPreference("temporal_priority")
                            Value = "recent_first"
                            Confidence = effectivenessScore
                            LastUpdated = DateTime.UtcNow
                        }
                        learnedPreferences <- preference :: learnedPreferences
                    
                    if strategy.MaxVectorMatches > 5 then
                        let preference = {
                            PreferenceType = ContextPreference("semantic_breadth")
                            Value = "comprehensive"
                            Confidence = effectivenessScore
                            LastUpdated = DateTime.UtcNow
                        }
                        learnedPreferences <- preference :: learnedPreferences
                
                startTime.Stop()
                if startTime.ElapsedMilliseconds > 50L then
                    printfn "[WARN] learnFromInteraction took %dms (target: <50ms)" startTime.ElapsedMilliseconds
                
                return learnedPreferences
                
            with
            | ex ->
                startTime.Stop()
                printfn "Error learning from interaction: %s" ex.Message
                return []
        }

    /// Adapts context assembly strategy based on learned user preferences
    let adaptContextStrategy (preferences: UserPreference list) : ContextAssemblyStrategy =
        let startTime = System.Diagnostics.Stopwatch.StartNew()
        try
            // Start with default strategy
            let mutable strategy = {
                PrioritizeRecent = true
                MaxHistoryEntries = 5
                MaxProjectEntries = 8
                MaxVectorMatches = 4
                MinRelevanceScore = 0.3
            }
            
            // Apply learned preferences with high confidence (>0.7)
            let highConfidencePrefs = preferences |> List.filter (fun p -> p.Confidence > 0.7)
            
            for pref in highConfidencePrefs do
                match pref.PreferenceType with
                | ContextPreference "temporal_priority" when pref.Value = "recent_first" ->
                    strategy <- { strategy with PrioritizeRecent = true; MaxHistoryEntries = min (strategy.MaxHistoryEntries + 2) 10 }
                    
                | ContextPreference "semantic_breadth" when pref.Value = "comprehensive" ->
                    strategy <- { strategy with MaxVectorMatches = min (strategy.MaxVectorMatches + 3) 15; MinRelevanceScore = max (strategy.MinRelevanceScore - 0.1) 0.1 }
                    
                | ContextPreference "detail_level" when pref.Value = "detailed" ->
                    strategy <- { strategy with MaxProjectEntries = min (strategy.MaxProjectEntries + 5) 20; MaxHistoryEntries = min (strategy.MaxHistoryEntries + 3) 12 }
                    
                | CodingStyle language when pref.Confidence > 0.8 ->
                    // For frequently used languages, prioritize project context
                    strategy <- { strategy with MaxProjectEntries = min (strategy.MaxProjectEntries + 4) 25 }
                    
                | ResponseFormat "code_examples" ->
                    // User likes code examples, so increase project context
                    strategy <- { strategy with MaxProjectEntries = min (strategy.MaxProjectEntries + 2) 15 }
                    
                | _ -> ()
            
            // Ensure strategy constraints are maintained
            let finalStrategy = {
                PrioritizeRecent = strategy.PrioritizeRecent
                MaxHistoryEntries = max 1 (min strategy.MaxHistoryEntries 15)
                MaxProjectEntries = max 1 (min strategy.MaxProjectEntries 30)
                MaxVectorMatches = max 1 (min strategy.MaxVectorMatches 20)
                MinRelevanceScore = max 0.1 (min strategy.MinRelevanceScore 0.9)
            }
            
            startTime.Stop()
            if startTime.ElapsedMilliseconds > 30L then
                printfn "[WARN] adaptContextStrategy took %dms (target: <30ms)" startTime.ElapsedMilliseconds
            
            finalStrategy
            
        with
        | ex ->
            startTime.Stop()
            printfn "Error adapting context strategy: %s" ex.Message
            // Return default strategy on error
            {
                PrioritizeRecent = true
                MaxHistoryEntries = 5
                MaxProjectEntries = 8
                MaxVectorMatches = 4
                MinRelevanceScore = 0.3
            }

    /// Tracks response effectiveness and updates learning metrics
    let trackResponseEffectiveness (interaction: InteractionRecord) (feedback: FeedbackType) : Async<unit> =
        async {
            let startTime = System.Diagnostics.Stopwatch.StartNew()
            try
                // Calculate effectiveness score based on feedback
                let responseTime = TimeSpan.FromSeconds(2.0) // Default estimate, could be passed as parameter
                let effectivenessScore = calculateEffectivenessScore interaction.Context responseTime (Some feedback)
                
                // Update interaction record with effectiveness score
                let updatedInteraction = { interaction with EffectivenessScore = Some effectivenessScore }
                
                // Learn from this interaction
                let! learnedPreferences = learnFromInteraction updatedInteraction
                
                // Store the updated effectiveness score and learned preferences
                // Note: In a real implementation, these would be persisted to the database
                if learnedPreferences.Length > 0 then
                    printfn $"[INFO] Learned {learnedPreferences.Length} preferences from interaction {interaction.Id}"
                    
                    // Log significant patterns
                    for pref in learnedPreferences do
                        if pref.Confidence > 0.8 then
                            printfn $"[INFO] High confidence learning: {pref.PreferenceType} -> {pref.Value} (confidence: {pref.Confidence:F2})"
                
                // Track effectiveness trends (could be expanded to detect performance degradation)
                if effectivenessScore < 0.3 then
                    printfn $"[WARN] Low effectiveness score ({effectivenessScore:F2}) for interaction {interaction.Id}. Consider reviewing strategy."
                elif effectivenessScore > 0.8 then
                    printfn $"[INFO] High effectiveness score ({effectivenessScore:F2}) for interaction {interaction.Id}. Strategy working well."
                
                startTime.Stop()
                if startTime.ElapsedMilliseconds > 100L then
                    printfn "[WARN] trackResponseEffectiveness took %dms (target: <100ms)" startTime.ElapsedMilliseconds
                
            with
            | ex ->
                startTime.Stop()
                printfn "Error tracking response effectiveness: %s" ex.Message
        }

    /// Gets user preferences from database for adaptation
    let getUserPreferencesFromDatabase (connectionString: string) (userId: string) : UserPreference list =
        try
            let appConfig = { 
                DbConnectionString = connectionString
                DbFilePath = connectionString.Replace("Data Source=", "")
                ChromaDbUrl = "http://localhost:8000"
                EmbeddingServiceUrl = "http://localhost:8001/embed"
                LocalLlmUrl = "http://localhost:8080/v1"
                LocalLlmApiKey = None
                GitLabApiUrl = "https://gitlab.com/api/v4"
                GitLabApiToken = ""
            }
            Database.getUserPreferences appConfig userId
        with
        | ex ->
            printfn "Error getting user preferences: %s" ex.Message
            []

    /// Gets user preferences from database for adaptive strategy
    let getUserPreferencesForAdaptation (connectionString: string) (userId: string) : Async<UserPreference list> =
        async {
            try
                return getUserPreferencesFromDatabase connectionString userId
            with
            | ex -> 
                printfn "Error retrieving user preferences: %s" ex.Message
                return []
        }

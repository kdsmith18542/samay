namespace Samay.Brain

open System
open Microsoft.Data.Sqlite
open System.Text.Json
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.VectorIndex
// open Samay.Agent

module Database =
    
    /// Configuration for database connection
    type DbConfig = {
        ConnectionString: string
    }
    
    /// Helper function to execute SQL queries
    let private executeNonQuery (connStr: string) (sql: string) (parameters: (string * obj) list) =
        use conn = new SqliteConnection(connStr)
        conn.Open()
        use cmd = new SqliteCommand(sql, conn)
        parameters |> List.iter (fun (name, value) -> cmd.Parameters.AddWithValue(name, value) |> ignore)
        cmd.ExecuteNonQuery() |> ignore
    
    /// Helper function to query and return a list of results
    let private query<'T> (connStr: string) (sql: string) (parameters: (string * obj) list) (mapper: SqliteDataReader -> 'T) =
        use conn = new SqliteConnection(connStr)
        conn.Open()
        use cmd = new SqliteCommand(sql, conn)
        parameters |> List.iter (fun (name, value) -> cmd.Parameters.AddWithValue(name, value) |> ignore)
        use reader = cmd.ExecuteReader()
        let results = ResizeArray<'T>()
        while reader.Read() do
            results.Add(mapper reader)
        results |> List.ofSeq
    
    /// Initialize database with required tables
    let initialize (config: AppConfig) =
        let createTables = """
            CREATE TABLE IF NOT EXISTS Interactions (
                Id TEXT PRIMARY KEY,
                Timestamp TEXT NOT NULL,
                ProjectId TEXT NOT NULL,
                Role TEXT NOT NULL,
                Content TEXT NOT NULL,
                QualityRating INTEGER DEFAULT 0
            );
            
            CREATE TABLE IF NOT EXISTS CuratedCode (
                Id TEXT PRIMARY KEY,
                Language TEXT NOT NULL,
                ProjectSource TEXT NOT NULL,
                Description TEXT NOT NULL,
                CodeSnippet TEXT NOT NULL,
                Tags TEXT NOT NULL
            );
            
            CREATE TABLE IF NOT EXISTS TrackedIssues (
                Id TEXT PRIMARY KEY,
                ProjectId TEXT NOT NULL,
                Title TEXT NOT NULL,
                Description TEXT NOT NULL,
                Status TEXT NOT NULL,
                DateOpened TEXT NOT NULL,
                ExternalUrl TEXT,
                GeneratedPlan TEXT
            );
            
            CREATE TABLE IF NOT EXISTS ProjectIndexEntries (
                ProjectId TEXT NOT NULL,
                FilePath TEXT NOT NULL,
                SymbolName TEXT NOT NULL,
                SymbolType TEXT NOT NULL,
                LineNumber INTEGER NOT NULL,
                Summary TEXT NOT NULL,
                EmbeddingId TEXT NOT NULL,
                Timestamp TEXT NOT NULL
            );
            
            CREATE TABLE IF NOT EXISTS ProjectFiles (
                Id TEXT PRIMARY KEY,
                ProjectId TEXT NOT NULL,
                FilePath TEXT NOT NULL,
                Content TEXT NOT NULL,
                FileSize INTEGER,
                Checksum TEXT,
                LastModified TEXT,
                Metadata TEXT
            );
            
            CREATE TABLE IF NOT EXISTS UserPreferences (
                Id TEXT PRIMARY KEY,
                UserId TEXT NOT NULL,
                PreferenceType TEXT NOT NULL,
                Value TEXT NOT NULL,
                Confidence REAL NOT NULL,
                LastUpdated TEXT NOT NULL,
                UNIQUE(UserId, PreferenceType, Value)
            );
            
            CREATE TABLE IF NOT EXISTS InteractionFeedback (
                Id TEXT PRIMARY KEY,
                UserId TEXT NOT NULL,
                SessionId TEXT NOT NULL,
                InteractionId TEXT NOT NULL,
                Command TEXT NOT NULL,
                Context TEXT NOT NULL,
                WasSuccessful BOOLEAN NOT NULL,
                UserFeedback TEXT,
                LLMResponse TEXT,
                Timestamp TEXT NOT NULL
            );
            
            CREATE TABLE IF NOT EXISTS VerifiedWorkflows (
                Id INTEGER PRIMARY KEY,
                SolvedIssueId TEXT NOT NULL,
                OriginalIssueTitle TEXT NOT NULL,
                OriginalIssueDescription TEXT NOT NULL,
                GeneratedPlan TEXT NOT NULL,
                InitialCodeAttempt TEXT NOT NULL,
                GeneratedTests TEXT NOT NULL,
                FinalCorrectCode TEXT NOT NULL,
                Timestamp TEXT NOT NULL,
                FOREIGN KEY (SolvedIssueId) REFERENCES TrackedIssues(Id)
            );
            
            CREATE TABLE IF NOT EXISTS FailedAttempts (
                Id INTEGER PRIMARY KEY,
                RelatedIssueTitle TEXT NOT NULL,
                RelatedIssueDescription TEXT NOT NULL,
                FailedCodeSnippet TEXT NOT NULL,
                ReasonForFailure TEXT,
                Timestamp TEXT NOT NULL
            );
            
            CREATE INDEX IF NOT EXISTS idx_interactions_project ON Interactions(ProjectId);
            CREATE INDEX IF NOT EXISTS idx_interactions_timestamp ON Interactions(Timestamp);
            CREATE INDEX IF NOT EXISTS idx_project_index_project ON ProjectIndexEntries(ProjectId);
            CREATE INDEX IF NOT EXISTS idx_project_index_file ON ProjectIndexEntries(FilePath);
            CREATE INDEX IF NOT EXISTS idx_user_preferences_user ON UserPreferences(UserId);
            CREATE INDEX IF NOT EXISTS idx_interaction_feedback_user ON InteractionFeedback(UserId);
            CREATE INDEX IF NOT EXISTS idx_verified_workflows_issue ON VerifiedWorkflows(SolvedIssueId);
            CREATE INDEX IF NOT EXISTS idx_failed_attempts_timestamp ON FailedAttempts(Timestamp);
        """
        
        try
            executeNonQuery config.DbConnectionString createTables []
            printfn "Database tables initialized successfully"
        with
        | ex -> 
            printfn $"Failed to initialize database: {ex.Message}"
            raise ex
    
    /// Save an interaction to the database
    let saveInteraction (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (interaction: Interaction) =
        let sql = """
            INSERT INTO Interactions (Id, Timestamp, ProjectId, Role, Content, QualityRating)
            VALUES (@id, @timestamp, @projectId, @role, @content, @qualityRating)
        """
        let parameters = [
            ("@id", box interaction.Id)
            ("@timestamp", box (interaction.Timestamp.ToString("O")))
            ("@projectId", box interaction.ProjectId)
            ("@role", box interaction.Role)
            ("@content", box interaction.Content)
            ("@qualityRating", box interaction.QualityRating)
        ]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Saved interaction {interaction.Id}"
        with
        | ex ->
            printfn $"Failed to save interaction: {ex.Message}"
    
    /// Get interactions for a project
    let getInteractions (config: AppConfig) (projectId: string) =
        let sql = "SELECT Id, Timestamp, ProjectId, Role, Content, QualityRating FROM Interactions WHERE ProjectId = @projectId ORDER BY Timestamp DESC"
        let parameters = [("@projectId", box projectId)]
        
        query config.DbConnectionString sql parameters (fun reader ->
            {
                Id = reader.GetString(0)
                Timestamp = DateTimeOffset.Parse(reader.GetString(1))
                ProjectId = reader.GetString(2)
                Role = reader.GetString(3)
                Content = reader.GetString(4)
                QualityRating = reader.GetInt32(5)
            })
    
    /// Save a project index entry
    let saveProjectIndexEntry (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (entry: ProjectIndexEntry) =
        let sql = """
            INSERT INTO ProjectIndexEntries (ProjectId, FilePath, SymbolName, SymbolType, LineNumber, Summary, EmbeddingId, Timestamp)
            VALUES (@projectId, @filePath, @symbolName, @symbolType, @lineNumber, @summary, @embeddingId, @timestamp)
        """
        let parameters = [
            ("@projectId", box entry.ProjectId)
            ("@filePath", box entry.FilePath)
            ("@symbolName", box entry.SymbolName)
            ("@symbolType", box entry.SymbolType)
            ("@lineNumber", box entry.LineNumber)
            ("@summary", box entry.Summary)
            ("@embeddingId", box entry.EmbeddingId)
            ("@timestamp", box (entry.Timestamp.ToString("O")))
        ]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Saved project index entry for {entry.SymbolName}"
        with
        | ex ->
            printfn $"Failed to save project index entry: {ex.Message}"
    
    /// Save curated code
    let saveCuratedCode (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (curated: CuratedCode) =
        let sql = """
            INSERT INTO CuratedCode (Id, Language, ProjectSource, Description, CodeSnippet, Tags)
            VALUES (@id, @language, @projectSource, @description, @codeSnippet, @tags)
        """
        let tagsJson = JsonSerializer.Serialize(curated.Tags)
        let parameters = [
            ("@id", box curated.Id)
            ("@language", box curated.Language)
            ("@projectSource", box curated.ProjectSource)
            ("@description", box curated.Description)
            ("@codeSnippet", box curated.CodeSnippet)
            ("@tags", box tagsJson)
        ]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Saved curated code {curated.Id}"
        with
        | ex ->
            printfn $"Failed to save curated code: {ex.Message}"
    
    /// Get curated code by language
    let getCuratedCode (config: AppConfig) (language: string) =
        let sql = "SELECT Id, Language, ProjectSource, Description, CodeSnippet, Tags FROM CuratedCode WHERE Language = @language"
        let parameters = [("@language", box language)]
        
        query config.DbConnectionString sql parameters (fun reader ->
            let tagsJson = reader.GetString(5)
            let tags = if String.IsNullOrEmpty(tagsJson) then [] else JsonSerializer.Deserialize<string list>(tagsJson)
            {
                Id = reader.GetString(0)
                Language = reader.GetString(1)
                ProjectSource = reader.GetString(2)
                Description = reader.GetString(3)
                CodeSnippet = reader.GetString(4)
                Tags = tags
            })
    
    /// Get all curated code
    let getAllCuratedCode (config: AppConfig) =
        let sql = "SELECT Id, Language, ProjectSource, Description, CodeSnippet, Tags FROM CuratedCode"
        let parameters = []
        
        query config.DbConnectionString sql parameters (fun reader ->
            let tagsJson = reader.GetString(5)
            let tags = if String.IsNullOrEmpty(tagsJson) then [] else JsonSerializer.Deserialize<string list>(tagsJson)
            {
                Id = reader.GetString(0)
                Language = reader.GetString(1)
                ProjectSource = reader.GetString(2)
                Description = reader.GetString(3)
                CodeSnippet = reader.GetString(4)
                Tags = tags
            })
    
    /// Save a project file
    let saveProjectFile (config: AppConfig) (projectFile: ProjectFile) =
        let sql = """
            INSERT INTO ProjectFiles (Id, ProjectId, FilePath, Content, FileSize, Checksum, LastModified, Metadata)
            VALUES (@id, @projectId, @filePath, @content, @fileSize, @checksum, @lastModified, @metadata)
        """
        let metadataJson = JsonSerializer.Serialize(projectFile.Metadata)
        let parameters = [
            ("@id", box projectFile.Id)
            ("@projectId", box projectFile.ProjectId)
            ("@filePath", box projectFile.FilePath)
            ("@content", box projectFile.Content)
            ("@fileSize", box projectFile.FileSize)
            ("@checksum", box projectFile.Checksum)
            ("@lastModified", box (projectFile.LastModified.ToString("O")))
            ("@metadata", box metadataJson)
        ]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Saved project file {projectFile.FilePath}"
        with
        | ex ->
            printfn $"Failed to save project file: {ex.Message}"
    
    /// Placeholder functions for compatibility
    let updateInteractionRating (config: AppConfig) (interactionId: string) (rating: int) =
        let sql = "UPDATE Interactions SET QualityRating = @rating WHERE Id = @id"
        let parameters = [("@rating", box rating); ("@id", box interactionId)]
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Updated interaction {interactionId} rating to {rating}"
        with
        | ex ->
            printfn $"Failed to update interaction rating: {ex.Message}"
    
    let saveToCache (config: AppConfig) (key: string) (value: string) =
        // Simple cache implementation - could be enhanced with a dedicated cache table
        printfn $"Cache save: {key} -> {value.Substring(0, min 50 value.Length)}..." 
    
    /// Save user preference to database
    let saveUserPreference (config: AppConfig) (userId: string) (preference: UserPreference) =
        let sql = """
            INSERT OR REPLACE INTO UserPreferences 
            (Id, UserId, PreferenceType, Value, Confidence, LastUpdated) 
            VALUES (@id, @userId, @preferenceType, @value, @confidence, @lastUpdated)
        """
        let preferenceTypeStr = 
            match preference.PreferenceType with
            | CodingStyle aspect -> $"coding_style_{aspect}"
            | FrameworkPreference domain -> $"framework_{domain}"
            | ResponseFormat context -> $"response_format_{context}"
            | ContextPreference queryType -> $"context_{queryType}"
        
        let parameters = [
            ("@id", box (System.Guid.NewGuid().ToString()))
            ("@userId", box userId)
            ("@preferenceType", box preferenceTypeStr)
            ("@value", box preference.Value)
            ("@confidence", box preference.Confidence)
            ("@lastUpdated", box (preference.LastUpdated.ToString("O")))
        ]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Saved user preference for {userId}: {preferenceTypeStr} -> {preference.Value}"
        with
        | ex ->
            printfn $"Failed to save user preference: {ex.Message}"
    
    /// Get user preferences from database
    let getUserPreferences (config: AppConfig) (userId: string) =
        let sql = """
            SELECT PreferenceType, Value, Confidence, LastUpdated
            FROM UserPreferences 
            WHERE UserId = @userId 
            ORDER BY Confidence DESC, LastUpdated DESC
        """
        let parameters = [("@userId", box userId)]
        
        query config.DbConnectionString sql parameters (fun reader ->
            let preferenceTypeStr = reader.GetString(0)
            let value = reader.GetString(1)
            let confidence = reader.GetDouble(2)
            let lastUpdated = DateTime.Parse(reader.GetString(3))
            
            let preferenceType = 
                if preferenceTypeStr.StartsWith("coding_style_") then
                    CodingStyle(preferenceTypeStr.Substring(13))
                elif preferenceTypeStr.StartsWith("framework_") then
                    FrameworkPreference(preferenceTypeStr.Substring(10))
                elif preferenceTypeStr.StartsWith("response_format_") then
                    ResponseFormat(preferenceTypeStr.Substring(16))
                elif preferenceTypeStr.StartsWith("context_") then
                    ContextPreference(preferenceTypeStr.Substring(8))
                else
                    ContextPreference("general")
            
            {
                PreferenceType = preferenceType
                Value = value
                Confidence = confidence
                LastUpdated = lastUpdated
            })
    
    /// Save a verified workflow to the database
    let saveVerifiedWorkflow (config: AppConfig) (workflow: VerifiedWorkflow) =
        let sql = """
            INSERT INTO VerifiedWorkflows (SolvedIssueId, OriginalIssueTitle, OriginalIssueDescription, GeneratedPlan, InitialCodeAttempt, GeneratedTests, FinalCorrectCode, Timestamp)
            VALUES (@solvedIssueId, @originalIssueTitle, @originalIssueDescription, @generatedPlan, @initialCodeAttempt, @generatedTests, @finalCorrectCode, @timestamp)
        """
        let parameters = [
            ("@solvedIssueId", box workflow.SolvedIssueId)
            ("@originalIssueTitle", box workflow.OriginalIssueTitle)
            ("@originalIssueDescription", box workflow.OriginalIssueDescription)
            ("@generatedPlan", box workflow.GeneratedPlan)
            ("@initialCodeAttempt", box workflow.InitialCodeAttempt)
            ("@generatedTests", box workflow.GeneratedTests)
            ("@finalCorrectCode", box workflow.FinalCorrectCode)
            ("@timestamp", box (workflow.Timestamp.ToString("O")))
        ]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Saved verified workflow for issue {workflow.SolvedIssueId}"
        with
        | ex ->
            printfn $"Failed to save verified workflow: {ex.Message}"

    /// Query verified workflows by issue ID
    let getVerifiedWorkflowsByIssueId (config: AppConfig) (issueId: string) =
        let sql = "SELECT * FROM VerifiedWorkflows WHERE SolvedIssueId = @issueId"
        let parameters = [("@issueId", box issueId)]
        
        query config.DbConnectionString sql parameters (fun reader ->
            {
                SolvedIssueId = reader.GetString(1)
                OriginalIssueTitle = reader.GetString(2)
                OriginalIssueDescription = reader.GetString(3)
                GeneratedPlan = reader.GetString(4)
                InitialCodeAttempt = reader.GetString(5)
                GeneratedTests = reader.GetString(6)
                FinalCorrectCode = reader.GetString(7)
                Timestamp = DateTimeOffset.Parse(reader.GetString(8))
            })

    /// Get all verified workflows
    let getAllVerifiedWorkflows (config: AppConfig) =
        let sql = "SELECT * FROM VerifiedWorkflows ORDER BY Timestamp DESC"
        let parameters = []
        
        query config.DbConnectionString sql parameters (fun reader ->
            {
                SolvedIssueId = reader.GetString(1)
                OriginalIssueTitle = reader.GetString(2)
                OriginalIssueDescription = reader.GetString(3)
                GeneratedPlan = reader.GetString(4)
                InitialCodeAttempt = reader.GetString(5)
                GeneratedTests = reader.GetString(6)
                FinalCorrectCode = reader.GetString(7)
                Timestamp = DateTimeOffset.Parse(reader.GetString(8))
            })
    
    /// Get tracked issues for a project
    let getTrackedIssues (config: AppConfig) (projectId: string) =
        let sql = "SELECT Id, ProjectId, Title, Description, Status, DateOpened, ExternalUrl, GeneratedPlan FROM TrackedIssues WHERE ProjectId = @projectId ORDER BY DateOpened DESC"
        let parameters = [("@projectId", box projectId)]
        
        query config.DbConnectionString sql parameters (fun reader ->
            {
                Id = reader.GetString(0)
                ProjectId = reader.GetString(1)
                Title = reader.GetString(2)
                Description = reader.GetString(3)
                Status = reader.GetString(4)
                DateOpened = DateTimeOffset.Parse(reader.GetString(5))
                ExternalUrl = reader.GetString(6)
                GeneratedPlan = if reader.IsDBNull(7) then None else Some(reader.GetString(7))
            })
    
    /// Save a tracked issue
    let saveTrackedIssue (config: AppConfig) (issue: TrackedIssue) =
        let sql = """
            INSERT INTO TrackedIssues (Id, ProjectId, Title, Description, Status, DateOpened, ExternalUrl, GeneratedPlan)
            VALUES (@id, @projectId, @title, @description, @status, @dateOpened, @externalUrl, @generatedPlan)
        """
        let parameters = [
            ("@id", box issue.Id)
            ("@projectId", box issue.ProjectId)
            ("@title", box issue.Title)
            ("@description", box issue.Description)
            ("@status", box issue.Status)
            ("@dateOpened", box (issue.DateOpened.ToString("O")))
            ("@externalUrl", box issue.ExternalUrl)
            ("@generatedPlan", box (match issue.GeneratedPlan with | Some plan -> plan | None -> null))
        ]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Saved tracked issue {issue.Id}"
        with
        | ex ->
            printfn $"Failed to save tracked issue: {ex.Message}"
    
    /// Update tracked issue status
    let updateTrackedIssueStatus (config: AppConfig) (issueId: string) (status: string) =
        let sql = "UPDATE TrackedIssues SET Status = @status WHERE Id = @id"
        let parameters = [("@status", box status); ("@id", box issueId)]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Updated tracked issue {issueId} status to {status}"
        with
        | ex ->
            printfn $"Failed to update tracked issue status: {ex.Message}"
    
    /// Update tracked issue generated plan
    let updateTrackedIssuePlan (config: AppConfig) (issueId: string) (plan: string) =
        let sql = "UPDATE TrackedIssues SET GeneratedPlan = @plan WHERE Id = @id"
        let parameters = [("@plan", box plan); ("@id", box issueId)]
        
        try
            executeNonQuery config.DbConnectionString sql parameters
            printfn $"Updated tracked issue {issueId} generated plan"
        with
        | ex ->
            printfn $"Failed to update tracked issue plan: {ex.Message}"
    
    // Correct type definitions and usage for FailedAttempts
    module FailedAttempts =

        type FailedAttempt = {
            RelatedIssueTitle: string
            RelatedIssueDescription: string
            FailedCodeSnippet: string
            ReasonForFailure: string
            Timestamp: DateTime
        }

        let saveFailedAttempt (config: DbConfig) (attempt: FailedAttempt) =
            let sql = "INSERT INTO FailedAttempts (RelatedIssueTitle, RelatedIssueDescription, FailedCodeSnippet, ReasonForFailure, Timestamp) VALUES (@title, @description, @snippet, @reason, @timestamp)"
            let parameters = [
                ("@title", box attempt.RelatedIssueTitle)
                ("@description", box attempt.RelatedIssueDescription)
                ("@snippet", box attempt.FailedCodeSnippet)
                ("@reason", box attempt.ReasonForFailure)
                ("@timestamp", box (attempt.Timestamp.ToString("O")))
            ]
            executeNonQuery config.ConnectionString sql parameters

        let queryFailedAttempts (config: DbConfig) (title: string) =
            let sql = "SELECT * FROM FailedAttempts WHERE RelatedIssueTitle LIKE @title"
            let parameters = [("@title", box ("%" + title + "%"))]
            query config.ConnectionString sql parameters (fun reader ->
                {
                    RelatedIssueTitle = reader.GetString(1)
                    RelatedIssueDescription = reader.GetString(2)
                    FailedCodeSnippet = reader.GetString(3)
                    ReasonForFailure = reader.GetString(4)
                    Timestamp = DateTime.Parse(reader.GetString(5))
                })
namespace Samay.Brain

open System
open Argu

/// Core data types for the Samay Brain
module Types =
    [<CLIMutable>]
    type Interaction = {
        Id: string
        Timestamp: DateTimeOffset
        ProjectId: string
        Role: string
        Content: string
        QualityRating: int
    }

    [<CLIMutable>]
    type CuratedCode = {
        Id: string
        Language: string
        ProjectSource: string
        Description: string
        CodeSnippet: string
        Tags: string list
    }

    [<CLIMutable>]
    type TrackedIssue = {
        Id: string
        ProjectId: string
        Title: string
        Description: string
        Status: string  // "open", "closed", "in-progress"
        DateOpened: DateTimeOffset
        ExternalUrl: string  // URL to the issue in an external system like GitLab
        GeneratedPlan: string option  // The agent's generated plan for this issue
    }

    [<CLIMutable>]
    type ProjectIndexEntry = {
        ProjectId: string
        FilePath: string
        SymbolName: string
        SymbolType: string  // "function", "class", "interface", "variable", etc.
        LineNumber: int
        Summary: string  // LLM-generated summary of the symbol
        EmbeddingId: string  // Reference to vector embedding
        Timestamp: DateTimeOffset
    }

    // Brain Consultation Types
    type QueryIntent = 
        | CodeAnalysis of language: string * scope: string
        | CodeGeneration of targetType: string
        | ProjectNavigation of path: string option
        | Learning of topic: string
        | Debugging of errorType: string option
        | General

    type ConversationEntry = {
        Id: string
        Query: string
        Response: string
        Timestamp: DateTimeOffset
        EffectivenessScore: float option
        Context: string
    }

    type VectorMatch = {
        Id: string
        Content: string
        Similarity: float
        Source: string
        Metadata: Map<string, string>
    }

    type ContextAssemblyStrategy = {
        PrioritizeRecent: bool
        MaxHistoryEntries: int
        MaxProjectEntries: int
        MaxVectorMatches: int
        MinRelevanceScore: float
    }

    type EnrichedContext = {
        Query: string
        Intent: QueryIntent
        RelevantHistory: ConversationEntry list
        ProjectContext: ProjectIndexEntry list
        SemanticMatches: VectorMatch list
        TokenCount: int
        AssemblyStrategy: ContextAssemblyStrategy
        AssembledContext: string
    }

    type InteractionRecord = {
        Id: string
        Query: string
        Response: string
        Context: EnrichedContext
        UserFeedback: int option
        EffectivenessScore: float option
        Timestamp: DateTimeOffset
    }

    type PreferenceType =
        | CodingStyle of aspect: string
        | FrameworkPreference of domain: string
        | ResponseFormat of context: string
        | ContextPreference of queryType: string

    type UserPreference = {
        PreferenceType: PreferenceType
        Value: string
        Confidence: float
        LastUpdated: DateTime
    }

    type FeedbackType =
        | Positive
        | Negative
        | Neutral
        | Rating of int

    type FileOperation =
        | Create of filePath: string * content: string
        | Delete of filePath: string

    // ---- STUBS FOR MISSING TYPES ----
    type ScanResult = {
        Id: string
        ScanId: string
        FilePath: string
        Status: string
        IssuesFound: bool
        Timestamp: DateTimeOffset
        Metadata: Map<string, string>
    }

    type Session = {
        Id: string
        StartTime: System.DateTimeOffset
        EndTime: System.DateTimeOffset option
        Title: string
        Description: string
        Interactions: Interaction list
        TotalTokensUsed: int
        Model: string
        Provider: string
        Status: string
        FilePath: string option
        ScanId: string option
        IssuesFound: int option
        Timestamp: System.DateTimeOffset option
        Metadata: Map<string, obj>
        // Additional fields needed by Database.fs
        Name: string
        Email: string option
        PasswordHash: string option
        Language: string option
        RootPath: string option
        Framework: string option
        CreatedAt: DateTimeOffset
        LastModified: DateTimeOffset
        LastLogin: DateTimeOffset option
        Content: string option
        ProjectName: string option
        UserName: string option
        UserEmail: string option
    }

    type ILogger =
        abstract member Log: string -> unit
        abstract member LogInformation: string -> unit
        abstract member LogWarning: string -> unit
        abstract member LogError: string -> unit

    // Brain consultation feedback and learning types
    type InteractionFeedback = {
        UserId: string
        SessionId: string
        InteractionId: string
        Command: string
        Context: string
        WasSuccessful: bool
        UserFeedback: string option
        LLMResponse: string option
        ContextUsed: string list
        Timestamp: DateTimeOffset
    }
    
    type ConsultationRequest = {
        UserId: string
        SessionId: string
        Query: string
        Context: {| 
            ProjectId: string option
            FilePath: string option
            CurrentCommand: string option
        |}
        MaxTokens: int
    }
    
    type ConsultationResult = {
        Context: EnrichedContext
        RequiresModelConsultation: bool
        RecommendedAction: string option
        ConfidenceScore: float
        // Additional fields used by BrainConsultation.fs
        EnrichedContext: EnrichedContext
        RelevantUserPreferences: string
        TokensUsed: int
    }

    // ---- MISSING TYPES FOR DATABASE SCHEMA ----
    
    [<CLIMutable>]
    type Project = {
        Id: string
        Name: string
        Description: string
        Language: string
        RootPath: string
        Framework: string
        Status: string
        CreatedAt: DateTimeOffset
        LastModified: DateTimeOffset
        Metadata: Map<string, obj>
    }

    [<CLIMutable>]
    type User = {
        Id: string
        Name: string
        Email: string
        PasswordHash: string
        CreatedAt: DateTimeOffset
        LastLogin: DateTimeOffset option
        Metadata: Map<string, string>
    }

    [<CLIMutable>]
    type ProjectFile = {
        Id: string
        ProjectId: string
        FilePath: string
        Content: string
        FileSize: int64
        Checksum: string
        LastModified: DateTimeOffset
        Metadata: Map<string, string>
    }

    [<CLIMutable>]
    type VerifiedWorkflow = {
        SolvedIssueId: string  // Changed from int to string to match TrackedIssues.Id
        OriginalIssueTitle: string
        OriginalIssueDescription: string
        GeneratedPlan: string
        InitialCodeAttempt: string
        GeneratedTests: string
        FinalCorrectCode: string
        Timestamp: DateTimeOffset
    }

    // ---- FAILURE PREDICTION TYPES ----
    
    type RiskLevel = 
        | LowRisk 
        | MediumRisk 
        | HighRisk

    [<CLIMutable>]
    type FailurePattern = {
        PatternName: string
        RiskLevel: RiskLevel
        Occurrences: int
        Suggestions: string list
    }

    [<CLIMutable>]
    type FailureAnalysisPattern = {
        FailureReason: string
        Frequency: int
        CommonCodePatterns: string list
        PreventionStrategies: string list
    }

    [<CLIMutable>]
    type FailurePrediction = {
        FailureProbability: float
        RiskLevel: RiskLevel
        PotentialIssues: string list
        PreventionRecommendations: string list
        IdentifiedRisks: FailurePattern list
        RecommendedActions: string list
        HistoricalContext: FailureAnalysisPattern list
    }

    [<CLIMutable>]
    type PreventionRecommendation = {
        Priority: string
        Recommendations: string list
        CodeReview: string
        Testing: string
    }

    // ---- LEARNING ENGINE TYPES ----
    
    type LearningPattern = {
        Pattern: string
        SuccessRate: float
        Context: string
        Solution: string
    }

    type LearningMetrics = {
        TotalSuccessfulWorkflows: int
        TotalFailedAttempts: int
        SuccessRate: float
        LearningTrends: string list
    }

    type FailurePredictionResult = {
        FailurePattern: string
        Reason: string
        Probability: float
    }

    // ---- WORKFLOW ANALYZER TYPES ----
    
    type SuccessPattern = {
        Patterns: (string * int) list
        SuccessCount: int
        AverageComplexity: float
        CommonSolutions: string list
    }

    type SolutionRecommendation = {
        RecommendedSolution: string
        Confidence: float
        SourceWorkflow: string  // Changed from int to string to match VerifiedWorkflow.SolvedIssueId
        Reasoning: string
    }

    // ---- DATABASE CONFIG TYPE ----
    
    type DbConfig = {
        ConnectionString: string
    }

    // ---- GIT INTEGRATION TYPES ----
    
    [<CLIMutable>]
    type SolutionHistory = {
        MergeCommit: string
        CommitMessage: string
        Diff: string
        FinalCode: string
        Timestamp: DateTimeOffset
    }

    // ---- WORKING MEMORY TYPES ----
    
    [<CLIMutable>]
    type WorkingMemorySummary = {
        Plan: string
        InitialCode: string
        Tests: string
    }

    // ---- CLI ARGUMENT TYPES FOR MISSING MODULES ----
    
    /// Arguments for the Debug subcommand
    type DebugArgs =
        | [<AltCommandLine("--debug-seatbelt")>] Seatbelt of string option
        | [<AltCommandLine("--debug-landlock")>] Landlock of string option
        | [<AltCommandLine("--debug-sandbox")>] Sandbox of string option
        | [<AltCommandLine("--debug-verbose")>] Verbose
        | [<AltCommandLine("--debug-output")>] Output of string
        | [<MainCommand; Last>] Command of string

        interface IArgParserTemplate with
            member s.Usage =
                match s with
                | Seatbelt _ -> "Run Seatbelt security scan"
                | Landlock _ -> "Run Landlock sandbox test"
                | Sandbox _ -> "Test sandbox functionality"
                | Verbose -> "Enable verbose output"
                | Output _ -> "Output file for results"
                | Command _ -> "Debug command to execute"

    /// Arguments for the MCP (Multi-Agent Communication Protocol) client
    type McpArgs =
        | [<AltCommandLine("--mcp-server")>] Server of string
        | [<AltCommandLine("--mcp-port")>] Port of int
        | [<AltCommandLine("--mcp-protocol")>] Protocol of string
        | [<AltCommandLine("--mcp-timeout")>] Timeout of int
        | [<AltCommandLine("--mcp-verbose")>] Verbose
        | [<AltCommandLine("--mcp-config")>] Config of string
        | [<MainCommand; Last>] Command of string

        interface IArgParserTemplate with
            member s.Usage =
                match s with
                | Server _ -> "MCP server address"
                | Port _ -> "MCP server port"
                | Protocol _ -> "MCP protocol version"
                | Timeout _ -> "Connection timeout in seconds"
                | Verbose -> "Enable verbose output"
                | Config _ -> "Configuration file path"
                | Command _ -> "MCP command to execute"

    /// Arguments for the Login subcommand
    type LoginArgs =
        | [<AltCommandLine("--username")>] Username of string
        | [<AltCommandLine("--password")>] Password of string
        | [<AltCommandLine("--token")>] Token of string option
        | [<MainCommand; Last>] Command of string
        interface IArgParserTemplate with
            member s.Usage =
                match s with
                | Username _ -> "Username for login"
                | Password _ -> "Password for login"
                | Token _ -> "Optional authentication token"
                | Command _ -> "Login command to execute"

    /// Arguments for the Proto subcommand
    type ProtoArgs =
        | [<AltCommandLine("--proto-version")>] Version of string
        | [<AltCommandLine("--proto-file")>] File of string
        | [<AltCommandLine("--proto-verbose")>] Verbose
        | [<MainCommand; Last>] Command of string
        interface IArgParserTemplate with
            member s.Usage =
                match s with
                | Version _ -> "Protocol version to use"
                | File _ -> "Protocol file path"
                | Verbose -> "Enable verbose output"
                | Command _ -> "Proto command to execute"

    // Re-export AppConfig from Config.fs for test and type visibility
    type AppConfig = Samay.Brain.Config.AppConfig
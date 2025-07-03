namespace Samay.Brain

open System
open System.IO
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.VectorIndex
open Samay.Brain.LLMProvider
open Samay.Brain.FileOperations
// open Samay.Brain.CommandHandler
open Samay.Brain.SemanticSearch

/// Main Brain module that orchestrates all components
module Brain =
    
    /// Brain instance that manages all components
    type BrainInstance = {
        Config: Samay.Brain.Config.AppConfig
        VectorIndex: VectorIndex.VectorIndexManager
        LLMProvider: ILLMProvider
        CurrentSession: Session option
        mutable IsInitialized: bool
    }
    
    /// Create default configuration
    let createDefaultConfig () : Samay.Brain.Config.AppConfig =
        {
            DbFilePath = "samay_brain.sqlite"
            ChromaDbUrl = "http://localhost:8000"
            EmbeddingServiceUrl = "http://localhost:8001/embed"
            LocalLlmUrl = "http://localhost:8080/v1"
            LocalLlmApiKey = None
            GitLabApiUrl = "https://gitlab.com/api/v4"
            GitLabApiToken = ""
            DbConnectionString = "Data Source=samay_brain.sqlite"
        }
    
    /// Use AppConfig directly (no conversion needed)
    let private getAppConfig (config: Samay.Brain.Config.AppConfig) : Samay.Brain.Config.AppConfig =
        config

    /// Initialize a new Brain instance
    let initializeBrain (config: Samay.Brain.Config.AppConfig option) : Async<Result<BrainInstance, string>> =
        async {
            try
                let cfg = config |> Option.defaultValue (createDefaultConfig ())
                
                // Create vector index manager
                let vectorIndex = VectorIndex.createVectorIndexManager cfg
                
                // Create LLM provider
                let llmConfig = LLMProvider.createLMStudioConfig "llama-3.2-3b"
                let llmProvider = LLMProvider.createProvider llmConfig
                
                // Try to initialize vector index collection, but don't fail if it's not available
                let! initResult = VectorIndex.initializeCollection vectorIndex
                let brain = {
                    Config = cfg
                    VectorIndex = vectorIndex
                    LLMProvider = llmProvider
                    CurrentSession = None
                    IsInitialized = true
                }
                
                match initResult with
                | Ok () ->
                    return Ok brain
                | Error msg ->
                    // Log the warning but continue without vector search
                    printfn "Warning: Vector index not available: %s" msg
                    return Ok brain
            with
            | ex -> return Error (sprintf "Failed to initialize brain: %s" ex.Message)
        }
    
    /// Create a new session
    let createSession (brain: BrainInstance) (title: string) (description: string) : Session =
        {
            Id = Guid.NewGuid().ToString()
            StartTime = DateTimeOffset.Now
            EndTime = None
            Title = title
            Description = description
            Interactions = []
            TotalTokensUsed = 0
            Model = "llama-3.2-3b"
            Provider = "lmstudio"
            Status = "active"
            FilePath = None
            ScanId = None
            IssuesFound = None
            Timestamp = Some (DateTimeOffset.Now)
            Metadata = Map.empty
            // Additional fields needed by Database.fs
            Name = title
            Email = None
            PasswordHash = None
            Language = None
            RootPath = None
            Framework = None
            CreatedAt = DateTimeOffset.Now
            LastModified = DateTimeOffset.Now
            LastLogin = None
            Content = None
            ProjectName = None
            UserName = None
            UserEmail = None
        }
    


    let processInput (brain: BrainInstance) (input: string) : Async<Result<string, string>> =
        async {
            if not brain.IsInitialized then
                return Error "Brain is not initialized"
            else
                try
                    if input.StartsWith("/") then
                        // Handle slash commands
                        return Error "Slash commands not yet implemented."
                    else
                        // Handle regular input - try to get semantic context, but continue without it if not available
                        let! contextResult = SemanticSearch.search brain.Config input "" 5
                        let (semanticContext, contextInfo) = 
                            match contextResult with
                            | Ok context -> (context.Documents |> List.collect id, sprintf "with %d context items" (context.Documents |> List.length))
                            | Error _ -> ([], "without semantic context")
                        
                        // Create interaction record
                        let interaction = {
                            Id = Guid.NewGuid().ToString()
                            Timestamp = DateTimeOffset.Now
                            ProjectId = "default"
                            Role = "user"
                            Content = input
                            QualityRating = 0
                        }
                        
                        // Try to add interaction to vector index for future context (ignore errors)
                        let doc = {
                            Id = interaction.Id
                            Document = interaction.Content
                            Metadata = Map [
                                "type", box "interaction"
                                "project_id", box interaction.ProjectId
                                "role", box interaction.Role
                                "timestamp", box (interaction.Timestamp.ToString("O"))
                            ]
                        }
                        let! _ = VectorIndex.addDocument brain.VectorIndex doc
                        return Ok (sprintf "Processing: %s (%s)" input contextInfo)
                with
                | ex -> return Error (sprintf "Error processing input: %s" ex.Message)
        }
    

    
    /// Add curated code to the knowledge base
    let addCuratedCode (brain: BrainInstance) (code: CuratedCode) : Async<Result<unit, string>> =
        async {
            let doc = {
                Id = code.Id.ToString()
                Document = $"{code.Description}

{code.CodeSnippet}"
                Metadata = Map [
                    "type", box "code"
                    "language", box code.Language
                    "project_source", box code.ProjectSource
                    "tags", box (String.Join(",", code.Tags))
                ]
            }
            return! VectorIndex.addDocument brain.VectorIndex doc
        }
    
    /// Search for relevant context
    let searchContext (brain: BrainInstance) (query: string) (maxResults: int) : Async<Result<VectorIndex.ChromaQueryResult, string>> =
        async {
            return! SemanticSearch.search brain.Config query "" maxResults
        }
    

    

    

    /// Shutdown the brain instance
    let shutdown (brain: BrainInstance) : Async<unit> =
        async {
            brain.IsInitialized <- false

            VectorIndex.dispose brain.VectorIndex
            brain.LLMProvider.Dispose()
        }

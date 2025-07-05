namespace Samay.Brain

open System
open System.IO
open System.Net.Http
open System.Text
open System.Text.Json
open System.Text.Json.Serialization
open System.Threading.Tasks
open System.Collections.Generic
open Samay.Brain.Types
open Samay.Brain.VectorIndex
// open Samay.Brain.BrainConsultation
open Samay.Brain.Database
open Samay.Brain.Config

/// Provider for interacting with various LLM services
module LLMProvider =
    [<CLIMutable>]
    type LLMMessage = {
        [<JsonPropertyName("role")>]
        Role: string
        [<JsonPropertyName("content")>]
        Content: string
    }

    [<CLIMutable>]
    type LLMRequest = {
        [<JsonPropertyName("model")>]
        Model: string
        [<JsonPropertyName("messages")>]
        Messages: LLMMessage list
        [<JsonPropertyName("temperature")>]
        Temperature: float
        [<JsonPropertyName("max_tokens")>]
        MaxTokens: int option
        [<JsonPropertyName("stream")>]
        Stream: bool
    }

    [<CLIMutable>]
    type LLMChoice = {
        [<JsonPropertyName("message")>]
        Message: LLMMessage
        [<JsonPropertyName("finish_reason")>]
        FinishReason: string option
    }

    [<CLIMutable>]
    type LLMResponse = {
        [<JsonPropertyName("id")>]
        Id: string option
        [<JsonPropertyName("model")>]
        Model: string option
        [<JsonPropertyName("choices")>]
        Choices: LLMChoice list
    }

    type LLMProviderType =
        | OpenAIChat
        | Anthropic
        | LMStudio
        | Custom of string

    type LLMConfig = {
        ProviderType: LLMProviderType
        ModelName: string
        ApiKey: string option
        BaseUrl: string option
        Temperature: float
        MaxTokens: int option
    }

    type LLMError =
        | InvalidConfiguration of string
        | RequestFailed of string
        | ParseError of string
        | ProviderError of string

    type ILLMProvider =
        inherit IDisposable
        abstract member GetCompletionAsync: string -> Async<Result<string, LLMError>>
        abstract member GetCompletionAsync: string * string -> Async<Result<string, LLMError>>
        abstract member GetCompletionAsync: LLMMessage list -> Async<Result<string, LLMError>>

    // ---- ASYNC PERSISTENCE WRAPPERS ----
    /// Async wrapper for persisting project index entries
    let persistProjectIndexAsync (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (projectId: string) (projectPath: string) (summary: string) : Async<Result<unit, string>> =
        async {
            try
                // Create a project-level index entry for the summary
                let entry: ProjectIndexEntry = {
                    ProjectId = projectId
                    FilePath = projectPath
                    SymbolName = "PROJECT_SUMMARY"
                    SymbolType = "project"
                    LineNumber = 0
                    Summary = summary
                    EmbeddingId = System.Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                }
                // Persist to database with vector indexing
                Database.saveProjectIndexEntry config vectorIndexManager entry
                return Ok ()
            with
            | ex -> return Error (sprintf "Failed to persist project index: %s" ex.Message)
        }

    /// Async wrapper for persisting curated code entries
    let persistCuratedCodeAsync (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (originalCode: string) (curatedCode: string) (language: string) (projectId: string) : Async<Result<unit, string>> =
        async {
            try
                // Create a curated code entry
                let curatedEntry: CuratedCode = {
                    Id = System.Guid.NewGuid().ToString()
                    Language = language
                    ProjectSource = projectId
                    Description = $"Curated {language} code"
                    CodeSnippet = curatedCode
                    Tags = [language; "curated"; "best-practices"]
                }
                // Persist to database with vector indexing
                Database.saveCuratedCode config vectorIndexManager curatedEntry
                return Ok ()
            with
            | ex -> return Error (sprintf "Failed to persist curated code: %s" ex.Message)
        }

    /// Async wrapper for persisting interaction records
    let persistInteractionAsync (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (projectId: string) (prompt: string) (response: string) : Async<Result<unit, string>> =
        async {
            try
                // Create an interaction entry
                let interaction: Interaction = {
                    Id = System.Guid.NewGuid().ToString()
                    Timestamp = DateTimeOffset.UtcNow
                    ProjectId = projectId
                    Role = "user"
                    Content = prompt
                    QualityRating = 0  // Default, can be updated with feedback
                }
                // Save interaction and also embed it for vector search
                Database.saveInteraction config vectorIndexManager interaction |> ignore
                // Start vector embedding in background (ignore result for fire-and-forget)
                async {
                    let! _ = VectorIndex.embedAndStoreInteraction vectorIndexManager interaction
                    return ()
                } |> Async.Start
                return Ok ()
            with
            | ex -> return Error (sprintf "Failed to persist interaction: %s" ex.Message)
        }

    /// Async wrapper for persisting feedback records
    let persistFeedbackAsync (config: AppConfig) (interactionId: string) (feedback: string) (rating: int) : Async<Result<unit, string>> =
        async {
            try
                // Update the interaction quality rating based on feedback
                Database.updateInteractionRating config interactionId rating
                
                // Log the feedback for learning purposes
                printfn $"[INFO] Feedback recorded for interaction {interactionId}: {feedback} (rating: {rating})"
                
                return Ok ()
            with
            | ex -> return Error (sprintf "Failed to persist feedback: %s" ex.Message)
        }

    /// Async wrapper for persisting cache entries
    let persistCacheAsync (config: AppConfig) (key: string) (value: string) : Async<Result<unit, string>> =
        async {
            try
                // Persist to cache table
                Database.saveToCache config key value
                return Ok ()
            with
            | ex -> return Error (sprintf "Failed to persist cache: %s" ex.Message)
        }

    type LLMProvider(config: LLMConfig) as this =
        let httpClient = new HttpClient()
        let jsonOptions = JsonSerializerOptions(PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower)
        
        do
            // Configure HTTP client based on provider type
            match config.ProviderType with
            | OpenAIChat when config.ApiKey.IsSome ->
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey.Value}")
            | Anthropic when config.ApiKey.IsSome ->
                httpClient.DefaultRequestHeaders.Add("x-api-key", config.ApiKey.Value)
                httpClient.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01")
            | LMStudio when config.ApiKey.IsSome ->
                // For llama.cpp server with Bearer token authentication using model name as API key
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey.Value}")
            | _ -> ()
            
            httpClient.Timeout <- TimeSpan.FromSeconds(60.0)  // Increase timeout for local LLM server
        
        let getEndpointUrl () =
            let baseUrl = 
                match config.BaseUrl with
                | Some url -> url.TrimEnd('/')
                | None ->
                    match config.ProviderType with
                    | OpenAIChat -> "https://api.openai.com/v1"
                    | Anthropic -> "https://api.anthropic.com/v1"
                    | LMStudio -> "http://localhost:8080/v1"
                    | Custom url -> url
            
            // If URL already contains the complete path (like 8080/v1), don't append /chat/completions
            let finalUrl =
                match config.ProviderType with
                | OpenAIChat | Custom _ -> $"{baseUrl}/chat/completions"
                | LMStudio -> 
                    if baseUrl.EndsWith("/v1") then 
                        $"{baseUrl}/chat/completions"
                    else
                        baseUrl // Use the URL as-is if it's already complete
                | Anthropic -> $"{baseUrl}/messages"
                
            printfn "[DEBUG] LLM API URL: %s" finalUrl
            finalUrl
        
        let createRequest messages =
            {
                Model = config.ModelName
                Messages = messages
                Temperature = config.Temperature
                MaxTokens = config.MaxTokens  // Use the configured max tokens
                Stream = false
            }
        
        member this.GetCompletionAsync(messages) =
            async {
                try
                    let request = createRequest messages
                    let json = JsonSerializer.Serialize(request, jsonOptions)
                    let content = new StringContent(json, Encoding.UTF8, "application/json")
                    
                    let! response = httpClient.PostAsync(getEndpointUrl(), content) |> Async.AwaitTask
                    let! responseContent = response.Content.ReadAsStringAsync() |> Async.AwaitTask
                    
                    if not response.IsSuccessStatusCode then
                        let errorMsg = $"HTTP {int response.StatusCode}: {responseContent}"
                        printfn "[LLM ERROR] %s" errorMsg
                        return Error (RequestFailed errorMsg)
                    else
                        try
                            let result = JsonSerializer.Deserialize<LLMResponse>(responseContent, jsonOptions)
                            match result.Choices with
                            | choice :: _ -> 
                                let cleanedContent = choice.Message.Content.Trim()
                                printfn "[LLM SUCCESS] Response length: %d chars" cleanedContent.Length
                                return Ok cleanedContent
                            | _ -> return Error (ParseError "No choices in response")
                        with ex ->
                            printfn "[LLM PARSE ERROR] %s" ex.Message
                            return Error (ParseError $"Failed to parse response: {ex.Message}")
                with 
                | :? System.Threading.Tasks.TaskCanceledException ->
                    printfn "[LLM TIMEOUT] Request timed out after 30 seconds"
                    return Error (RequestFailed "Request timed out - LLM server may be slow or unavailable")
                | ex ->
                    printfn "[LLM REQUEST ERROR] %s" ex.Message
                    return Error (RequestFailed $"Request failed: {ex.Message}")
            }
        
        interface ILLMProvider with
            member this.GetCompletionAsync(prompt) =
                async {
                    let messages = [{ Role = "user"; Content = prompt }]
                    return! this.GetCompletionAsync(messages)
                }
            
            member this.GetCompletionAsync(systemPrompt, userMessage) =
                async {
                    let messages = [
                        { Role = "system"; Content = systemPrompt }
                        { Role = "user"; Content = userMessage }
                    ]
                    return! this.GetCompletionAsync(messages)
                }
            
            member this.GetCompletionAsync(messages) =
                this.GetCompletionAsync(messages)
            
            member _.Dispose() =
                httpClient.Dispose()
                GC.SuppressFinalize(this)
    
    /// Creates a new LLM provider with the specified configuration
    let createProvider (config: LLMConfig) : ILLMProvider =
        // Validate configuration
        match config.ProviderType, config.ApiKey with
        | OpenAIChat, None ->
            raise (ArgumentException("API key is required for OpenAI provider"))
        | Anthropic, None ->
            raise (ArgumentException("API key is required for Anthropic provider"))
        | _ -> ()
        
        new LLMProvider(config) :> ILLMProvider
    
    /// Creates a default OpenAI provider configuration
    let createOpenAIConfig (apiKey: string) (model: string) =
        {
            ProviderType = OpenAIChat
            ModelName = model
            ApiKey = Some apiKey
            BaseUrl = None
            Temperature = 0.7
            MaxTokens = Some 2000
        }
    
    /// Creates a default LM Studio provider configuration
    let createLMStudioConfig (model: string) =
        {
            ProviderType = LMStudio
            ModelName = model
            ApiKey = None
            BaseUrl = Some "http://localhost:8080/v1"
            Temperature = 0.7
            MaxTokens = Some 2000
        }
    
    /// Creates a llama.cpp provider configuration (CUDA-enabled local server)
    let createLlamaCppConfig (model: string) (apiKey: string option) =
        {
            ProviderType = LMStudio  // Use LMStudio type since it uses OpenAI-compatible API
            ModelName = model
            ApiKey = apiKey
            BaseUrl = Some "http://localhost:8080/v1"  // Use v1 endpoint explicitly
            Temperature = 0.7
            MaxTokens = Some 100  // Keep responses short to avoid timeouts
        }

    /// Creates a default Anthropic provider configuration
    let createAnthropicConfig (apiKey: string) (model: string) =
        {
            ProviderType = Anthropic
            ModelName = model
            ApiKey = Some apiKey
            BaseUrl = None
            Temperature = 0.7
            MaxTokens = Some 2000
        }

    /// Generate documentation for code
    let generateDocstring (provider: ILLMProvider) (code: string) (language: string) : Async<Result<string, string>> =
        async {
            let systemPrompt = """You are a documentation expert. Generate clear, concise docstrings for the given code.
Follow these guidelines:
- Use standard docstring format for the language
- Include parameter and return type information
- Describe the purpose and behavior of the code
- Include any exceptions that may be thrown
- Include units of measurement where applicable
- Document side effects"""

            let userPrompt = $"""
Please generate a docstring for the following {language} code.
Return ONLY the docstring with no additional explanations or markdown formatting.

CODE:
```{language}
{code}
```"""

            let! result = provider.GetCompletionAsync(systemPrompt, userPrompt)
            match result with
            | Ok docstring ->
                // Clean up the response to ensure it's just the docstring
                let cleaned = docstring.Trim([|'\n'; '\r'; '`'; ' '|])
                // Remove markdown code block markers if present
                if cleaned.StartsWith("```") then 
                    let lines = cleaned.Split([|'\n'; '\r'|], StringSplitOptions.RemoveEmptyEntries)
                    if lines.Length > 1 then 
                        let firstLine = lines.[0]
                        if firstLine.StartsWith("```") && firstLine.ToLower().Contains(language.ToLower()) then
                            return Ok (String.Join("\n", lines.[1..]))
                        else
                            return Ok cleaned
                    else
                        return Ok cleaned
                else
                    return Ok cleaned
            | Error e -> 
                return Error (sprintf "Failed to generate docstring: %A" e)
        }

    /// Generate documentation for an entire file
    let documentFile (provider: ILLMProvider) (filePath: string) (language: string) : Async<Result<string, string>> =
        async {
            try
                let! fileContent = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                return! generateDocstring provider fileContent language
            with
            | :? IOException as ex ->
                return Error (sprintf "Error reading file %s: %s" filePath ex.Message)
            | ex ->
                return Error (sprintf "Unexpected error: %s" ex.Message)
        }

    /// Explain code functionality
    let generateExplanation (provider: ILLMProvider) (code: string) (language: string) : Async<Result<string, string>> =
        async {
            let systemPrompt = """You are a code explanation expert. Provide clear, educational explanations of code functionality."""

            let userPrompt = $"""
Explain the following {language} code:

CODE:
```{language}
{code}
```"""

            let! result = provider.GetCompletionAsync(systemPrompt, userPrompt)
            match result with
            | Ok explanation -> 
                return Ok explanation
            | Error e -> 
                return Error (sprintf "%A" e)
        }

    /// Index a project and persist the ProjectIndex record
    let indexProject (provider: ILLMProvider) (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (projectId: string) (projectPath: string) : Async<Result<string, string>> =
        async {
            try
                // Read all code files in the project directory (simple example: *.fs, *.fsx, *.cs)
                let exts = [ ".fs"; ".fsx"; ".cs" ]
                let files =
                    Directory.GetFiles(projectPath, "*.*", SearchOption.AllDirectories)
                    |> Array.filter (fun f -> exts |> List.exists (fun ext -> f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                let! codeSnippets =
                    files
                    |> Array.map (fun file -> File.ReadAllTextAsync(file) |> Async.AwaitTask)
                    |> Async.Parallel
                let code = String.Join("\n\n", codeSnippets)
                // Use LLM to summarize project (could be improved)
                let! summaryResult = provider.GetCompletionAsync($"Summarize this project:\n{code}")
                match summaryResult with
                | Ok summary ->
                    // Persist ProjectIndex (async wrapper)
                    let! persistResult = persistProjectIndexAsync config vectorIndexManager projectId projectPath summary
                    match persistResult with
                    | Ok _ -> return Ok summary
                    | Error e -> return Error (sprintf "Failed to persist ProjectIndex: %A" e)
                | Error e -> return Error (sprintf "Failed to summarize project: %A" e)
            with ex ->
                return Error (sprintf "Error indexing project: %s" ex.Message)
        }

    /// Curate code and persist CuratedCode record
    let curateCode (provider: ILLMProvider) (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (projectId: string) (code: string) (language: string) : Async<Result<string, string>> =
        async {
            let! result = provider.GetCompletionAsync($"Curate this {language} code for best practices and readability:\n{code}")
            match result with
            | Ok curated ->
                let! persistResult = persistCuratedCodeAsync config vectorIndexManager code curated language projectId
                match persistResult with
                | Ok _ -> return Ok curated
                | Error e -> return Error (sprintf "Failed to persist CuratedCode: %A" e)
            | Error e -> return Error (sprintf "Failed to curate code: %A" e)
        }

    /// Persist an interaction (prompt/response pair)
    let persistInteraction (provider: ILLMProvider) (config: AppConfig) (vectorIndexManager: VectorIndex.VectorIndexManager) (projectId: string) (prompt: string) (response: string) : Async<Result<unit, string>> =
        async {
            let! result = persistInteractionAsync config vectorIndexManager projectId prompt response
            match result with
            | Ok _ -> return Ok ()
            | Error e -> return Error (sprintf "Failed to persist interaction: %A" e)
        }

    /// Persist feedback for an interaction
    let persistFeedback (provider: ILLMProvider) (config: AppConfig) (interactionId: string) (feedback: string) (rating: int) : Async<Result<unit, string>> =
        async {
            let! result = persistFeedbackAsync config interactionId feedback rating
            match result with
            | Ok _ -> return Ok ()
            | Error e -> return Error (sprintf "Failed to persist feedback: %A" e)
        }

    /// Persist a cache entry
    let persistCache (provider: ILLMProvider) (config: AppConfig) (key: string) (value: string) : Async<Result<unit, string>> =
        async {
            let! result = persistCacheAsync config key value
            match result with
            | Ok _ -> return Ok ()
            | Error e -> return Error (sprintf "Failed to persist cache: %A" e)
        }

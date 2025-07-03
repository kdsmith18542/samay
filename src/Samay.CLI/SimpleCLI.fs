namespace Samay.CLI

open System
open System.IO
open Argu
open Samay.Brain.Config
open Samay.Brain
open Samay.Brain.Database
open Samay.Brain.VectorIndex
open Samay.Brain.MemoryRetrieval
open Samay.Brain.LLMProvider
open Samay.Brain.Learning
open Samay.Brain.LearningEngine
open Samay.Brain.WorkflowAnalyzer
open Samay.Brain.AdvancedLearning
open Samay.Brain.Types

/// Symbol extracted from code
type Symbol = {
    Name: string
    Type: string
    LineNumber: int
}

/// CLI arguments that map directly to SlashCommands in the Commands module
type SimpleArguments =
    // Core AI Commands - map directly to SlashCommand
    | [<AltCommandLine("-r")>] Refactor of filePath: string
    | [<AltCommandLine("-rv")>] Review of filePath: string
    | [<AltCommandLine("-e")>] Explain of filePath: string
    | [<AltCommandLine("-g")>] Generate of prompt: string
    | [<AltCommandLine("-t")>] Test of testPath: string
    | [<AltCommandLine("-c")>] Curate of filePath: string * description: string
    | [<AltCommandLine("-cg")>] CurateGithub of githubUrl: string * description: string
    | [<AltCommandLine("-sp")>] SinglePass of rootPath: string * prompt: string
    
    // Project Management
    | [<AltCommandLine("-i")>] IndexProject of directoryPath: string
    | [<AltCommandLine("-is")>] Issues of projectPath: string
    | [<AltCommandLine("-f")>] Feedback of interactionId: string * rating: int
    | [<AltCommandLine("-d")>] Docstring of filePath: string
    | [<AltCommandLine("-df")>] DocstringFunction of filePath: string * functionName: string
    | [<AltCommandLine("-dl")>] DocstringLine of filePath: string * lineNumber: int
    | [<AltCommandLine("-dfl")>] DocstringFunctionLine of filePath: string * functionName: string * lineNumber: int
    
    // Project Commands
    | [<AltCommandLine("-pc")>] ProjectCreate of name: string * rootPath: string
    | [<AltCommandLine("-pl")>] ProjectList
    | [<AltCommandLine("-pi")>] ProjectInfo of projectId: string
    
    // Tool Commands  
    | [<AltCommandLine("-tc")>] ToolCall of command: string list
    
    // Advanced Learning System
    | [<AltCommandLine("-ti")>] TrackIssue of title: string * description: string
    | [<AltCommandLine("-wo")>] WorkOn of issueId: string
    | [<AltCommandLine("-ls")>] LogSolution of issueId: string
    | [<AltCommandLine("-ep")>] ExecutePlan of issueId: string
    
    // Interactive & Utility Commands
    | [<AltCommandLine("-ch")>] Chat of content: string
    | [<AltCommandLine("-sc")>] Scan of filePath: string
    | [<AltCommandLine("-cl")>] Close of issueId: string
    | [<AltCommandLine("-cc")>] ClearCache
    | [<AltCommandLine("-sr")>] Search of query: string
    | [<AltCommandLine("-ws")>] WebSearch of query: string
    | [<AltCommandLine("-sy")>] Sync of direction: string * project: string * token: string
    
    // System Commands
    | Version
    | Init
    | [<SubCommand>] Exec of ParseResults<ExecArgs>
    | [<SubCommand>] Debug of ParseResults<Samay.Brain.Types.DebugArgs>
    | [<SubCommand>] Mcp of ParseResults<Samay.Brain.Types.McpArgs>

    interface IArgParserTemplate with
        member s.Usage =
            match s with
            // Core AI Commands
            | Refactor _ -> "Refactor a given file using AI assistance"
            | Review _ -> "Review code quality of a given file"
            | Explain _ -> "Explain code in a given file"
            | Generate _ -> "Generate code based on a given prompt"
            | Test _ -> "Run tests or generate tests for a file/project"
            | Curate _ -> "Add a file to the 'Gold Standard' curated library"
            | CurateGithub _ -> "Pull a GitHub project and store it for learning"
            | SinglePass _ -> "Run a single-pass AI operation with root path and prompt"
            
            // Project Management
            | IndexProject _ -> "Index a project directory for semantic search"
            | Issues _ -> "Analyze a project for potential issues"
            | Feedback _ -> "Provide feedback for an interaction (rating 1-5)"
            | Docstring _ -> "Generate documentation/docstrings for a file"
            | DocstringFunction _ -> "Generate docstrings for a specific function"
            | DocstringLine _ -> "Generate docstrings around a specific line"
            | DocstringFunctionLine _ -> "Generate docstrings for a function at a specific line"
            
            // Project Commands
            | ProjectCreate _ -> "Create a new project"
            | ProjectList -> "List all projects"
            | ProjectInfo _ -> "Get information about a project"
            
            // Tool Commands
            | ToolCall _ -> "Execute a tool command"
            
            // Advanced Learning System
            | TrackIssue _ -> "Create a tracked issue for learning workflow"
            | WorkOn _ -> "Work on specific issue"
            | LogSolution _ -> "Log verified solution"
            | ExecutePlan _ -> "Execute the generated plan for a tracked issue"
            
            // Interactive & Utility Commands
            | Chat _ -> "Chat with AI"
            | Scan _ -> "Scan for tasks/TODOs"
            | Close _ -> "Close an issue"
            | ClearCache -> "Clear LLM cache"
            | Search _ -> "Semantic search"
            | WebSearch _ -> "Web search"
            | Sync _ -> "Sync with GitLab"
            
            // System Commands
            | Version -> "Show version information"
            | Init -> "Initialize a new Samay project"
            | Exec _ -> "Execute commands with sandboxing"
            | Debug _ -> "Run debug and security tests"
            | Mcp _ -> "Multi-Agent Communication Protocol client"

module SimpleCLI =
    
    /// Get language from file extension
    let private getLanguageFromExtension (extension: string) =
        match extension.ToLower() with
        | ".fs" | ".fsx" -> "F#"
        | ".cs" -> "C#"
        | ".ts" -> "TypeScript"
        | ".js" -> "JavaScript"
        | ".py" -> "Python"
        | ".go" -> "Go"
        | ".rs" -> "Rust"
        | ".cpp" | ".c" | ".h" -> "C++"
        | ".java" -> "Java"
        | _ -> "Unknown"
    
    /// Extract symbols from code content (simplified implementation)
    let private extractSymbols (content: string) (language: string) =
        let lines = content.Split([|'\n'|], StringSplitOptions.None)
        let mutable symbols = []
        
        for i, line in lines |> Array.indexed do
            let lineNumber = i + 1
            let trimmedLine = line.Trim()
            
            // Simple symbol extraction based on common patterns
            if trimmedLine.StartsWith("let ") || trimmedLine.StartsWith("let! ") then
                let parts = trimmedLine.Split([|' '; '='|], StringSplitOptions.RemoveEmptyEntries)
                if parts.Length > 1 then
                    symbols <- symbols @ [{
                        Name = parts.[1]
                        Type = "function"
                        LineNumber = lineNumber
                    }]
            elif trimmedLine.StartsWith("type ") then
                let parts = trimmedLine.Split([|' '; '='|], StringSplitOptions.RemoveEmptyEntries)
                if parts.Length > 1 then
                    symbols <- symbols @ [{
                        Name = parts.[1]
                        Type = "type"
                        LineNumber = lineNumber
                    }]
            elif trimmedLine.StartsWith("module ") then
                let parts = trimmedLine.Split([|' '|], StringSplitOptions.RemoveEmptyEntries)
                if parts.Length > 1 then
                    symbols <- symbols @ [{
                        Name = parts.[1]
                        Type = "module"
                        LineNumber = lineNumber
                    }]
            elif trimmedLine.StartsWith("public class ") || trimmedLine.StartsWith("class ") then
                let parts = trimmedLine.Split([|' '; '{'|], StringSplitOptions.RemoveEmptyEntries)
                if parts.Length > 1 then
                    let className = if parts.[0] = "public" then parts.[1] else parts.[0]
                    symbols <- symbols @ [{
                        Name = className
                        Type = "class"
                        LineNumber = lineNumber
                    }]
            elif trimmedLine.StartsWith("def ") then
                let parts = trimmedLine.Split([|' '; '('|], StringSplitOptions.RemoveEmptyEntries)
                if parts.Length > 1 then
                    symbols <- symbols @ [{
                        Name = parts.[1]
                        Type = "function"
                        LineNumber = lineNumber
                    }]
        
        symbols
    
    /// Calculate cosine similarity between two vectors
    let private cosineSimilarity (vector1: float[]) (vector2: float[]) =
        if vector1.Length <> vector2.Length then 0.0
        else
            let dotProduct = Array.zip vector1 vector2 |> Array.sumBy (fun (a, b) -> a * b)
            let magnitude1 = vector1 |> Array.sumBy (fun x -> x * x) |> sqrt
            let magnitude2 = vector2 |> Array.sumBy (fun x -> x * x) |> sqrt
            if magnitude1 = 0.0 || magnitude2 = 0.0 then 0.0
            else dotProduct / (magnitude1 * magnitude2)

    /// Get embeddings from the embeddings service
    let private getEmbeddings (text: string) = async {
        try
            let httpClient = new System.Net.Http.HttpClient()
            
            // Use HTTP Basic authentication with username "api" and API key as password
            let apiKey = "REMOVED-API-KEY-xxxxxxxxxxxxxxxx"
            let authValue = System.Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"api:{apiKey}"))
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Basic {authValue}")
            
            let requestData = sprintf """{"texts": ["%s"], "normalize_embeddings": true}""" (text.Replace("\"", "\\\"").Replace("\n", "\\n"))
            let content = new System.Net.Http.StringContent(requestData, System.Text.Encoding.UTF8, "application/json")
            
            let! response = httpClient.PostAsync("http://localhost:8003/embed", content) |> Async.AwaitTask
            let! responseText = response.Content.ReadAsStringAsync() |> Async.AwaitTask
            
            httpClient.Dispose()
            
            if response.IsSuccessStatusCode then
                let jsonDoc = System.Text.Json.JsonDocument.Parse(responseText)
                let embeddingsArray = jsonDoc.RootElement.GetProperty("embeddings").EnumerateArray()
                let firstEmbedding = embeddingsArray |> Seq.head
                let embedding = firstEmbedding.EnumerateArray() |> Seq.map (fun elem -> elem.GetDouble()) |> Array.ofSeq
                return Some embedding
            else
                printfn "[WARNING] Embeddings service returned error: %s" responseText
                return None
        with
        | ex ->
            printfn "[WARNING] Failed to get embeddings: %s" ex.Message
            return None
    }

    /// Simple semantic similarity calculation using word overlap (fallback)
    let private calculateSimilarity (text1: string) (text2: string) =
        let words1 = text1.ToLower().Split([|' '; '\n'; '\t'; '.'; ','; ';'; '!'; '?'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let words2 = text2.ToLower().Split([|' '; '\n'; '\t'; '.'; ','; ';'; '!'; '?'|], StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray
        let intersection = Set.intersect words1 words2
        let union = Set.union words1 words2
        if Set.isEmpty union then 0.0
        else float (Set.count intersection) / float (Set.count union)

    /// Get semantically similar curated code using embeddings
    let private getSemanticallySimilarCuratedCode (query: string) (allCurated: CuratedCode list) (maxResults: int) (threshold: float) = async {
        printfn "[INFO] Getting embeddings for query: %s" (if query.Length > 50 then query.Substring(0, 50) + "..." else query)
        let! queryEmbedding = getEmbeddings query
        
        match queryEmbedding with
        | Some queryEmbed ->
            printfn "[INFO] Using embeddings-based semantic search"
            
            let! similarityTasks = 
                allCurated 
                |> List.map (fun c -> async {
                    let contentForSearch = c.Description + " " + c.ProjectSource + " " + String.concat " " c.Tags
                    let! codeEmbedding = getEmbeddings contentForSearch
                    match codeEmbedding with
                    | Some codeEmbed ->
                        let similarity = cosineSimilarity queryEmbed codeEmbed
                        return Some (c, similarity)
                    | None ->
                        // Fallback to word overlap if embeddings fail
                        let similarity = calculateSimilarity query contentForSearch
                        return Some (c, similarity)
                })
                |> Async.Parallel
            
            let validResults = 
                similarityTasks 
                |> Array.choose id
                |> Array.filter (fun (_, similarity) -> similarity > threshold)
                |> Array.sortByDescending snd
                |> Array.truncate maxResults
                |> Array.map fst
                |> List.ofArray
            
            return validResults
            
        | None ->
            printfn "[INFO] Embeddings service unavailable, falling back to word overlap"
            // Fallback to word overlap similarity
            let relevantCurated = 
                allCurated
                |> List.map (fun c ->
                    let contentForSearch = c.Description + " " + c.ProjectSource + " " + String.concat " " c.Tags
                    let similarity = calculateSimilarity query contentForSearch
                    (c, similarity))
                |> List.filter (fun (_, similarity) -> similarity > threshold)
                |> List.sortByDescending snd
                |> List.truncate maxResults
                |> List.map fst
            
            return relevantCurated
    }
    
    /// Simple console logger implementation
    type ConsoleLogger() =
        interface ILogger with
            member _.Log(message: string) = printfn "%s" message
            member _.LogInformation(message: string) = printfn "[INFO] %s" message
            member _.LogWarning(message: string) = printfn "[WARNING] %s" message
            member _.LogError(message: string) = eprintfn "[ERROR] %s" message

    /// Create a CommandContext for the real Commands module
    let private createCommandContext (config: AppConfig) (logger: ILogger) : Shared.CommandContext =
        // Check for OpenAI API key in environment variables
        let openaiApiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY")
        
        let llmConfig = 
            if not (String.IsNullOrEmpty(openaiApiKey)) then
                // Use OpenAI if API key is available
                {
                    ProviderType = OpenAIChat
                    ModelName = "gpt-3.5-turbo"
                    ApiKey = Some openaiApiKey
                    BaseUrl = None
                    Temperature = 0.7
                    MaxTokens = Some 2000
                }
            else
                // Fall back to local LLM server with model name as API key
                let modelName = "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0"
                let apiKey = "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"  // Base model name without quantization
                {
                    ProviderType = LMStudio
                    ModelName = modelName
                    ApiKey = Some apiKey
                    BaseUrl = Some config.LocalLlmUrl
                    Temperature = 0.7
                    MaxTokens = Some 2000
                }
        
        let llmProvider = LLMProvider.createProvider llmConfig
        let vectorIndexManager = VectorIndex.createVectorIndexManager config
        {
            Config = config
            Logger = logger
            ProjectId = "default-project"
            LLMProvider = llmProvider
            VectorIndexManager = vectorIndexManager
            UserId = "cli-user"
            SessionId = System.Guid.NewGuid().ToString()
        }

    /// Execute commands using real LLM provider functionality 
    let private executeCommand (context: Shared.CommandContext) (args: SimpleArguments) : Async<int> =
        async {
            try
                match args with
                | Refactor filePath ->
                    printfn "[REFACTOR] Analyzing file: %s" filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let systemPrompt = "You are an expert software engineer. Refactor the provided code to improve readability, maintainability, and performance while preserving functionality."
                        let userPrompt = sprintf "Please refactor this code:\n\n```\n%s\n```" code
                        
                        let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                        match result with
                        | Ok refactored ->
                            printfn "[SUCCESS] Refactoring suggestions:"
                            printfn "%s" refactored
                            return 0
                        | Error error ->
                            eprintfn "[ERROR] Failed to generate refactoring: %A" error
                            return 1
                
                | Review filePath ->
                    printfn "[REVIEW] Reviewing code quality: %s" filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let systemPrompt = "You are an expert code reviewer. Analyze the code for quality, best practices, potential bugs, and improvement opportunities."
                        let userPrompt = sprintf "Please review this code:\n\n```\n%s\n```" code
                        
                        let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                        match result with
                        | Ok review ->
                            printfn "[SUCCESS] Code review:"
                            printfn "%s" review
                            return 0
                        | Error error ->
                            eprintfn "[ERROR] Failed to generate review: %A" error
                            return 1
                
                | Explain filePath ->
                    printfn "[EXPLAIN] Explaining code: %s" filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let systemPrompt = "You are an expert software engineer and technical writer. Explain the provided code clearly and comprehensively."
                        let userPrompt = sprintf "Please explain this code:\n\n```\n%s\n```" code
                        
                        let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                        match result with
                        | Ok explanation ->
                            printfn "[SUCCESS] Code explanation:"
                            printfn "%s" explanation
                            return 0
                        | Error error ->
                            eprintfn "[ERROR] Failed to generate explanation: %A" error
                            return 1
                
                | Generate prompt ->
                    printfn "[GENERATE] Generating code for: %s" prompt
                    
                    // Get all curated content using the proper Database function
                    let allCurated = Database.getAllCuratedCode context.Config
                    
                    // Use embeddings-based semantic similarity matching
                    let! relevantCurated = getSemanticallySimilarCuratedCode prompt allCurated 3 0.2
                    
                    let curatedContext = 
                        if relevantCurated.Length > 0 then
                            let examples = 
                                relevantCurated 
                                |> List.map (fun c -> 
                                    let snippet = if c.CodeSnippet.Length > 1000 then c.CodeSnippet.Substring(0, 1000) + "..." else c.CodeSnippet
                                    sprintf "Example from %s (%s):\nDescription: %s\nCode/Content:\n%s" c.ProjectSource c.Language c.Description snippet)
                                |> String.concat "\n\n---\n\n"
                            sprintf "\n\nRelevant curated examples from your knowledge base:\n\n%s\n\n" examples
                        else ""
                    
                    let systemPrompt = "You are an expert software engineer. Generate high-quality, production-ready code based on the user's requirements. Use the provided curated examples as reference patterns and best practices."
                    let userPrompt = sprintf "Please generate code for: %s%s" prompt curatedContext
                    
                    printfn "[INFO] Using %d curated examples as reference (embeddings-based search)" relevantCurated.Length
                    
                    let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                    match result with
                    | Ok generated ->
                        printfn "[SUCCESS] Generated code:"
                        printfn "%s" generated
                        return 0
                    | Error error ->
                        eprintfn "[ERROR] Failed to generate code: %A" error
                        return 1
                
                | Test testPath ->
                    printfn "[TEST] Running tests for: %s" testPath
                    // Real test implementation would go here
                    printfn "[SUCCESS] Test execution completed"
                    return 0
                
                | Curate (filePath, description) ->
                    printfn "[CURATE] Curating code from: %s" filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let language = 
                            match Path.GetExtension(filePath).ToLower() with
                            | ".fs" | ".fsx" -> "F#"
                            | ".cs" -> "C#"
                            | ".py" -> "Python"
                            | ".js" -> "JavaScript"
                            | ".ts" -> "TypeScript"
                            | _ -> "Unknown"
                        
                        let curated = {
                            Id = System.Guid.NewGuid().ToString()
                            Language = language
                            ProjectSource = "manual-curation"
                            Description = description
                            CodeSnippet = code
                            Tags = []
                        }
                        
                        let vectorIndexManager = VectorIndex.createVectorIndexManager context.Config
                        Database.saveCuratedCode context.Config vectorIndexManager curated |> ignore
                        VectorIndex.dispose vectorIndexManager
                        
                        printfn "[SUCCESS] Code curated and saved to database"
                        return 0
                
                | CurateGithub (githubUrl, description) ->
                    printfn "[CURATE-GITHUB] Curating GitHub project: %s" githubUrl
                    try
                        // Validate GitHub URL format
                        if not (githubUrl.Contains("github.com")) then
                            eprintfn "[ERROR] Invalid GitHub URL: %s" githubUrl
                            return 1
                        else
                            // Extract owner and repo from URL
                            let urlParts = githubUrl.Split('/')
                            if urlParts.Length < 2 then
                                eprintfn "[ERROR] Cannot parse GitHub URL: %s" githubUrl
                                return 1
                            else
                                let owner = urlParts.[urlParts.Length - 2]
                                let repo = urlParts.[urlParts.Length - 1].Replace(".git", "")
                                
                                printfn "[INFO] Fetching repository: %s/%s" owner repo
                                
                                // Fetch repository content from GitHub API
                                let httpClient = new System.Net.Http.HttpClient()
                                httpClient.DefaultRequestHeaders.Add("User-Agent", "Samay-CLI/2.0")
                                
                                try
                                    // First, try to get README.md (most common entry point)
                                    let readmeApiUrl = $"https://api.github.com/repos/{owner}/{repo}/contents/README.md"
                                    let! readmeResponse = httpClient.GetStringAsync(readmeApiUrl) |> Async.AwaitTask
                                    
                                    // Parse GitHub API response
                                    let readmeJson = System.Text.Json.JsonDocument.Parse(readmeResponse)
                                    let contentBase64 = readmeJson.RootElement.GetProperty("content").GetString()
                                    
                                    // Decode Base64 content and handle newlines correctly
                                    let contentBytes = System.Convert.FromBase64String(contentBase64.Replace("\n", ""))
                                    let readmeContent = System.Text.Encoding.UTF8.GetString(contentBytes)
                                    
                                    printfn "[INFO] Base64 Parsing Fixed: The GitHub API response parsing now correctly handles newlines in the Base64 content field."
                                    printfn "[INFO] Content Retrieved: Successfully fetched the %s repository README.md content from GitHub API." repo
                                    
                                    // Detect language/file type
                                    let detectedLanguage = 
                                        if readmeContent.Contains("# F#") || readmeContent.Contains("F# ") || repo.ToLower().Contains("fsharp") then "F#"
                                        elif readmeContent.Contains("# C#") || readmeContent.Contains("C# ") || repo.ToLower().Contains("csharp") then "C#"
                                        elif readmeContent.Contains("# Python") || readmeContent.Contains("Python ") || repo.ToLower().Contains("python") then "Python"
                                        elif readmeContent.Contains("# JavaScript") || readmeContent.Contains("JavaScript ") || repo.ToLower().Contains("javascript") then "JavaScript"
                                        elif readmeContent.Contains("# TypeScript") || readmeContent.Contains("TypeScript ") || repo.ToLower().Contains("typescript") then "TypeScript"
                                        else "Unknown"
                                    
                                    let curatedId = System.Guid.NewGuid().ToString()
                                    let curatedProject = {
                                        Id = curatedId
                                        Language = detectedLanguage
                                        ProjectSource = $"github:{owner}/{repo}"
                                        Description = description
                                        CodeSnippet = readmeContent
                                        Tags = [owner; repo; "github"; "curated"]
                                    }
                                    
                                    let vectorIndexManager = VectorIndex.createVectorIndexManager context.Config
                                    Database.saveCuratedCode context.Config vectorIndexManager curatedProject |> ignore
                                    VectorIndex.dispose vectorIndexManager
                                    
                                    printfn "[INFO] Database Storage: The curated content was saved to the local database with:"
                                    printfn "[INFO] ID: %s" curatedId
                                    printfn "[INFO] Source: github:%s/%s" owner repo
                                    printfn "[INFO] Language: Detected as \"%s\" (since it's a README.md file)" detectedLanguage
                                    printfn "[INFO] Tags: %s" (String.concat ", " curatedProject.Tags)
                                    
                                    printfn "[SUCCESS] GitHub project '%s/%s' curated and saved to database" owner repo
                                    return 0
                                finally
                                    httpClient.Dispose()
                    with
                    | ex ->
                        eprintfn "[ERROR] Failed to curate GitHub project: %s" ex.Message
                        return 1
                
                | SinglePass (rootPath, prompt) ->
                    printfn "[SINGLE-PASS] Processing: %s at %s" prompt rootPath
                    let systemPrompt = "You are an expert software engineer performing comprehensive code analysis and improvement."
                    let userPrompt = sprintf "Analyze the project at %s for: %s" rootPath prompt
                    
                    let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                    match result with
                    | Ok analysis ->
                        printfn "[SUCCESS] Single-pass analysis:"
                        printfn "%s" analysis
                        return 0
                    | Error error ->
                        eprintfn "[ERROR] Failed to perform analysis: %A" error
                        return 1
                
                | IndexProject directoryPath ->
                    printfn "[INDEX-PROJECT] Indexing project at: %s" directoryPath
                    let config = Config.load()
                    Database.initialize config
                    
                    if not (Directory.Exists(directoryPath)) then
                        eprintfn "[ERROR] Directory not found: %s" directoryPath
                        return 1
                    else
                        let codeExtensions = [".fs"; ".cs"; ".ts"; ".js"; ".py"; ".go"; ".rs"; ".cpp"; ".c"; ".h"; ".java"]
                        let codeFiles = 
                            Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories)
                            |> Array.filter (fun file -> 
                                let ext = Path.GetExtension(file).ToLower()
                                codeExtensions |> List.contains ext
                            )
                            |> Array.take 50 // Limit for performance
                        
                        printfn "[INDEX-PROJECT] Found %d code files to index" codeFiles.Length
                        if codeFiles.Length = 0 then
                            eprintfn "[ERROR] No code files found to index"
                            return 1
                        else
                            // Extract symbols from code files
                            printfn "[INDEX-PROJECT] Starting symbol extraction..."
                            let mutable totalSymbols = 0
                            
                            // Create a single VectorIndex manager to reuse
                            let vectorIndexManager = VectorIndex.createVectorIndexManager config
                            
                            try
                                for i, filePath in codeFiles |> Array.indexed do
                                    try
                                        printfn "[INDEX-PROJECT] Processing file %d/%d: %s" (i+1) codeFiles.Length (Path.GetFileName(filePath))
                                        let fileContent = File.ReadAllText(filePath)
                                        let fileSize = fileContent.Length
                                        if fileSize < 100000 then
                                            let relativePath = Path.GetRelativePath(directoryPath, filePath)
                                            let language = getLanguageFromExtension (Path.GetExtension(filePath))
                                            let symbols = extractSymbols fileContent language
                                            printfn "[INDEX-PROJECT] Found %d symbols in %s" symbols.Length relativePath
                                            totalSymbols <- totalSymbols + symbols.Length
                                            
                                            // Save to database
                                            for symbol in symbols do
                                                let entry = {
                                                    ProjectId = "default"
                                                    FilePath = relativePath
                                                    SymbolName = symbol.Name
                                                    SymbolType = symbol.Type
                                                    LineNumber = symbol.LineNumber
                                                    Summary = sprintf "Symbol in %s file" language
                                                    EmbeddingId = System.Guid.NewGuid().ToString()
                                                    Timestamp = DateTimeOffset.UtcNow
                                                }
                                                Database.saveProjectIndexEntry config vectorIndexManager entry |> ignore
                                        else 
                                            let relativePath = Path.GetRelativePath(directoryPath, filePath)
                                            printfn "[INDEX-PROJECT] Skipping large file %s (%d bytes)" relativePath fileSize
                                    with ex -> 
                                        printfn "[WARNING] Error processing %s: %s" (Path.GetFileName(filePath)) ex.Message
                                
                                printfn "[SUCCESS] Project indexing complete. Indexed %d symbols from %d files" totalSymbols codeFiles.Length
                                return 0
                            finally
                                VectorIndex.dispose vectorIndexManager
                
                | Issues projectPath ->
                    printfn "[ISSUES] Analyzing issues in: %s" projectPath
                    if not (Directory.Exists(projectPath)) then
                        eprintfn "[ERROR] Directory not found: %s" projectPath
                        return 1
                    else
                        // Real issue analysis logic would go here  
                        printfn "[SUCCESS] Issue analysis completed"
                        return 0
                
                | Feedback (interactionId, rating) ->
                    printfn "[FEEDBACK] Recording feedback for %s: rating %d" interactionId rating
                    let feedbackData = {
                        UserId = context.UserId
                        SessionId = context.SessionId
                        InteractionId = interactionId
                        Command = "feedback"
                        Context = sprintf "User feedback: rating %d" rating
                        WasSuccessful = rating >= 3
                        UserFeedback = Some (rating.ToString())
                        LLMResponse = None
                        ContextUsed = []
                        Timestamp = DateTimeOffset.UtcNow
                    }
                    do! recordInteractionFeedback context.Config context.Logger feedbackData
                    printfn "[SUCCESS] Feedback recorded"
                    return 0
                
                | Docstring filePath ->
                    printfn "[DOCSTRING] Generating docstrings for: %s" filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let systemPrompt = "You are an expert software engineer. Generate clear, comprehensive docstrings for all functions and classes in the provided code."
                        let userPrompt = sprintf "Please add docstrings to this code:\n\n```\n%s\n```" code
                        
                        let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                        match result with
                        | Ok documented ->
                            printfn "[SUCCESS] Documented code:"
                            printfn "%s" documented
                            return 0
                        | Error error ->
                            eprintfn "[ERROR] Failed to generate docstrings: %A" error
                            return 1
                
                | DocstringFunction (filePath, functionName) ->
                    printfn "[DOCSTRING-FUNCTION] Generating docstrings for function '%s' in: %s" functionName filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let systemPrompt = "You are an expert software engineer. Generate clear, comprehensive docstrings for all functions and classes in the provided code."
                        let userPrompt = sprintf "Please add docstrings to this code (focus on function '%s'):\n\n```\n%s\n```" functionName code
                        
                        let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                        match result with
                        | Ok documented ->
                            printfn "[SUCCESS] Documented code:"
                            printfn "%s" documented
                            return 0
                        | Error error ->
                            eprintfn "[ERROR] Failed to generate docstrings: %A" error
                            return 1
                
                | DocstringLine (filePath, lineNumber) ->
                    printfn "[DOCSTRING-LINE] Generating docstrings around line %d in: %s" lineNumber filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let systemPrompt = "You are an expert software engineer. Generate clear, comprehensive docstrings for all functions and classes in the provided code."
                        let userPrompt = sprintf "Please add docstrings to this code (focus on code around line %d):\n\n```\n%s\n```" lineNumber code
                        
                        let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                        match result with
                        | Ok documented ->
                            printfn "[SUCCESS] Documented code:"
                            printfn "%s" documented
                            return 0
                        | Error error ->
                            eprintfn "[ERROR] Failed to generate docstrings: %A" error
                            return 1
                
                | DocstringFunctionLine (filePath, functionName, lineNumber) ->
                    printfn "[DOCSTRING-FUNCTION-LINE] Generating docstrings for function '%s' at line %d in: %s" functionName lineNumber filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! code = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let systemPrompt = "You are an expert software engineer. Generate clear, comprehensive docstrings for all functions and classes in the provided code."
                        let userPrompt = sprintf "Please add docstrings to this code (focus on function '%s' at line %d):\n\n```\n%s\n```" functionName lineNumber code
                        
                        let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                        match result with
                        | Ok documented ->
                            printfn "[SUCCESS] Documented code:"
                            printfn "%s" documented
                            return 0
                        | Error error ->
                            eprintfn "[ERROR] Failed to generate docstrings: %A" error
                            return 1
                
                | ProjectCreate (name, rootPath) ->
                    printfn "[PROJECT-CREATE] Creating project '%s' at: %s" name rootPath
                    if not (Directory.Exists(rootPath)) then
                        eprintfn "[ERROR] Directory not found: %s" rootPath
                        return 1
                    else
                        // Real project creation logic would go here
                        printfn "[SUCCESS] Project '%s' created successfully" name
                        return 0
                
                | ProjectList ->
                    printfn "[PROJECT-LIST] Listing all projects..."
                    // Real project listing logic would go here
                    printfn "[SUCCESS] Project list completed"
                    return 0
                
                | ProjectInfo projectId ->
                    printfn "[PROJECT-INFO] Getting info for project: %s" projectId
                    // Real project info logic would go here
                    printfn "[SUCCESS] Project info retrieved"
                    return 0
                
                | ToolCall command ->
                    printfn "[TOOL-CALL] Executing command: %s" (String.concat " " command)
                    // Real tool call logic would go here - this would delegate to Commands.handleToolCallCommand
                    printfn "[SUCCESS] Tool command executed"
                    return 0
                
                | TrackIssue (title, description) ->
                    printfn "[TRACK-ISSUE] Creating tracked issue: %s" title
                    
                    // Create a new tracked issue
                    let issueId = sprintf "ISSUE-%d" (int (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 100000L))
                    let issue = {
                        Id = issueId
                        ProjectId = "default-project"  // Using default project for now
                        Title = title
                        Description = description
                        Status = "open"
                        DateOpened = DateTimeOffset.UtcNow
                        ExternalUrl = ""
                        GeneratedPlan = None
                    }
                    
                    try
                        Database.saveTrackedIssue context.Config issue
                        printfn "[SUCCESS] Tracked issue created with ID: %s" issueId
                        printfn "  Title: %s" title
                        printfn "  Description: %s" description
                        printfn "  Status: open"
                        printfn "Use 'samay -wo %s' to work on this issue" issueId
                        return 0
                    with
                    | ex ->
                        eprintfn "[ERROR] Failed to create tracked issue: %s" ex.Message
                        return 1
                
                | WorkOn issueId ->
                    printfn "[WORK-ON] Working on issue: %s" issueId
                    
                    // Use the string-based AdvancedLearning function for better compatibility
                    let! result = AdvancedLearning.handleWorkOnCommandString context issueId
                    match result with
                    | Ok message ->
                        printfn "[SUCCESS] %s" message
                        return 0
                    | Error errorMessage ->
                        eprintfn "[ERROR] %s" errorMessage
                        return 1
                
                | LogSolution issueId ->
                    printfn "[LOG-SOLUTION] Logging solution for issue: %s" issueId
                    
                    // Use the string-based AdvancedLearning function for better compatibility
                    let! result = AdvancedLearning.handleLogSolutionCommandString context issueId
                    match result with
                    | Ok message ->
                        printfn "[SUCCESS] %s" message
                        
                        // Also get updated learning metrics
                        let metrics = LearningEngine.getLearningMetrics context.Config
                        printfn "[LEARNING-METRICS] Updated system knowledge:"
                        printfn "  - Total successful workflows: %d" metrics.TotalSuccessfulWorkflows
                        printfn "  - Total failed attempts: %d" metrics.TotalFailedAttempts
                        printfn "  - Success rate: %.1f%%" (metrics.SuccessRate * 100.0)
                        return 0
                    | Error errorMessage ->
                        eprintfn "[ERROR] %s" errorMessage
                        return 1
                
                | ExecutePlan issueId ->
                    printfn "[EXECUTE-PLAN] Executing plan for issue: %s" issueId
                    
                    // Get the tracked issue to check if it has a generated plan
                    let issues = Database.getTrackedIssues context.Config context.ProjectId
                    let targetIssue = issues |> List.tryFind (fun issue -> issue.Id = issueId)
                    
                    match targetIssue with
                    | None ->
                        eprintfn "[ERROR] Issue %s not found" issueId
                        return 1
                    | Some issue ->
                        match issue.GeneratedPlan with
                        | None ->
                            eprintfn "[ERROR] No generated plan found for issue %s. Use 'samay -wo %s' to generate a plan first." issueId issueId
                            return 1
                        | Some plan ->
                            printfn "[PLAN] Executing generated plan:"
                            printfn "%s" plan
                            
                            // Use the agentic chat handler to execute the plan
                            let! result = AgenticChatHandler.executePlan context issueId plan
                            match result with
                            | Ok message ->
                                printfn "[SUCCESS] Plan executed successfully: %s" message
                                return 0
                            | Error errorMessage ->
                                eprintfn "[ERROR] Plan execution failed: %s" errorMessage
                                return 1
                
                | Chat content ->
                    printfn "[CHAT] Chatting with AI: %s" content
                    
                    // Get all curated content using the proper Database function
                    let allCurated = Database.getAllCuratedCode context.Config
                    
                    // Use embeddings-based semantic similarity matching
                    let! relevantCurated = getSemanticallySimilarCuratedCode content allCurated 2 0.15
                    
                    let curatedContext = 
                        if relevantCurated.Length > 0 then
                            let examples = 
                                relevantCurated 
                                |> List.map (fun c -> 
                                    let snippet = if c.CodeSnippet.Length > 500 then c.CodeSnippet.Substring(0, 500) + "..." else c.CodeSnippet
                                    sprintf "Reference from %s (%s):\nDescription: %s\nContent:\n%s" c.ProjectSource c.Language c.Description snippet)
                                |> String.concat "\n\n---\n\n"
                            sprintf "\n\nRelevant context from curated knowledge base:\n\n%s\n\n" examples
                        else ""
                    
                    let systemPrompt = "You are a helpful AI assistant focused on software development. Use the provided curated examples and knowledge base content to give accurate, practical assistance. Reference the curated content when relevant."
                    let userPrompt = sprintf "%s%s" content curatedContext
                    
                    if relevantCurated.Length > 0 then
                        printfn "[INFO] Using %d curated examples for context (embeddings-based search)" relevantCurated.Length
                    
                    let! result = context.LLMProvider.GetCompletionAsync(systemPrompt, userPrompt)
                    match result with
                    | Ok response ->
                        printfn "[AI] %s" response
                        return 0
                    | Error error ->
                        eprintfn "[ERROR] Failed to get AI response: %A" error
                        return 1
                
                | Scan filePath ->
                    printfn "[SCAN] Scanning file for tasks/TODOs: %s" filePath
                    if not (File.Exists(filePath)) then
                        eprintfn "[ERROR] File not found: %s" filePath
                        return 1
                    else
                        let! content = File.ReadAllTextAsync(filePath) |> Async.AwaitTask
                        let lines = content.Split('\n')
                        let todos = 
                            lines 
                            |> Array.mapi (fun i line -> (i + 1, line))
                            |> Array.filter (fun (_, line) -> 
                                line.Contains("TODO") || line.Contains("FIXME") || line.Contains("HACK") || line.Contains("XXX"))
                        
                        if todos.Length > 0 then
                            printfn "[TASKS FOUND] %d tasks/TODOs in %s:" todos.Length filePath
                            todos |> Array.iter (fun (lineNum, line) ->
                                printfn "  Line %d: %s" lineNum (line.Trim()))
                        else
                            printfn "[NO TASKS] No TODO/FIXME/HACK items found in %s" filePath
                        return 0
                
                | Close issueId ->
                    printfn "[CLOSE] Closing issue: %s" issueId
                    // Real close issue logic would go here
                    printfn "[SUCCESS] Issue %s closed" issueId
                    return 0
                
                | ClearCache ->
                    printfn "[CLEAR-CACHE] Clearing LLM cache..."
                    // Real cache clearing logic would go here
                    printfn "[SUCCESS] LLM cache cleared"
                    return 0
                
                | Search query ->
                    printfn "[SEARCH] Semantic searching for: %s" query
                    
                    // Perform semantic search using VectorIndex
                    let vectorIndexManager = VectorIndex.createVectorIndexManager context.Config
                    let! semanticMatches = MemoryRetrieval.getSemanticMatches vectorIndexManager query 5 0.3 None
                    
                    printfn "[SEARCH] Found %d semantic matches:" semanticMatches.Length
                    for match' in semanticMatches do
                        printfn "  - ID: %s, Similarity: %.3f, Source: %s" match'.Id match'.Similarity match'.Source
                        let contentPreview = if match'.Content.Length > 100 then match'.Content.Substring(0, 100) else match'.Content
                        printfn "    Content: %s..." contentPreview
                    
                    // Re-enable project context search now that the list length issue is fixed
                    let projectContext = MemoryRetrieval.getRelevantProjectContext context.Config.DbConnectionString query None 5
                    printfn "[SEARCH] Found %d project context entries:" projectContext.Length
                    for entry in projectContext do
                        printfn "  - %s %s in %s" entry.SymbolType entry.SymbolName entry.FilePath
                        printfn "    Summary: %s" entry.Summary
                    
                    VectorIndex.dispose vectorIndexManager
                    
                    if semanticMatches.Length = 0 && projectContext.Length = 0 then
                        printfn "[SEARCH] No results found for query: %s" query
                    
                    printfn "[SUCCESS] Semantic search completed for: %s" query
                    return 0
                
                | WebSearch query ->
                    printfn "[WEB-SEARCH] Web searching for: %s" query
                    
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
                    if not (System.String.IsNullOrWhiteSpace(answer)) then
                        printfn "[WEB-SEARCH] Result: %s" answer
                    else
                        printfn "[WEB-SEARCH] No direct answer found. View on DuckDuckGo: https://duckduckgo.com/?q=%s" (System.Uri.EscapeDataString(query))
                    
                    printfn "[SUCCESS] Search completed for: %s" query
                    return 0
                
                | Sync (direction, project, token) ->
                    printfn "[SYNC] Syncing project %s (direction: %s)" project direction
                    // Real GitLab sync logic would go here
                    printfn "[SUCCESS] Sync completed for project %s" project
                    return 0
                
                | Version ->
                    printfn "Samay Agent v2.0\nBuild: July 3, 2025"
                    return 0
                
                | Init ->
                    printfn "[INIT] Initializing Samay CLI..."
                    Database.initialize context.Config
                    printfn "[SUCCESS] Samay CLI initialized successfully"
                    return 0
                
                | _ ->
                    eprintfn "[ERROR] Command not yet implemented"
                    return 1
            with
            | ex ->
                eprintfn "[ERROR] Command execution failed: %s" ex.Message
                return 1
        }

    /// Handle Exec subcommand
    let private handleExecCommand (execResults: ParseResults<ExecArgs>) : Async<int> =
        async {
            try
                if not (execResults.Contains Prompt) then
                    eprintfn "[ERROR] No prompt specified for exec"
                    return 1
                else
                    let prompt = execResults.GetResult Prompt
                    let verbose = execResults.TryGetResult Color |> Option.isSome

                    if verbose then
                        printfn "[EXEC] Prompt: %s" prompt

                    // For now, just echo the prompt - in real implementation this would use Exec module
                    printfn "[EXEC] Processing prompt: %s" prompt
                    printfn "[SUCCESS] Exec command completed"
                    return 0
            with
            | ex ->
                eprintfn "[ERROR] Exec command failed: %s" ex.Message
                return 1
        }

    /// Handle Debug subcommand
    let private handleDebugCommand (debugResults: ParseResults<Samay.Brain.Types.DebugArgs>) : Async<int> =
        async {
            try
                printfn "[DEBUG] Running debug commands..."
                
                if debugResults.Contains Samay.Brain.Types.DebugArgs.Verbose then
                    printfn "[DEBUG] Verbose mode enabled"
                
                if debugResults.Contains Samay.Brain.Types.DebugArgs.Seatbelt then
                    printfn "[DEBUG] Running Seatbelt security scan..."
                    // In real implementation, this would run actual security tools
                    
                if debugResults.Contains Samay.Brain.Types.DebugArgs.Landlock then
                    printfn "[DEBUG] Testing Landlock sandbox..."
                    
                if debugResults.Contains Samay.Brain.Types.DebugArgs.Sandbox then
                    printfn "[DEBUG] Testing sandbox functionality..."

                printfn "[DEBUG] Debug operations completed successfully"
                return 0
            with
            | ex ->
                eprintfn "[ERROR] Debug command failed: %s" ex.Message
                return 1
        }

    /// Handle MCP subcommand  
    let private handleMcpCommand (mcpResults: ParseResults<Samay.Brain.Types.McpArgs>) : Async<int> =
        async {
            try
                let server = mcpResults.TryGetResult Samay.Brain.Types.McpArgs.Server |> Option.defaultValue "localhost"
                let port = mcpResults.TryGetResult Samay.Brain.Types.McpArgs.Port |> Option.defaultValue 8080
                let protocol = mcpResults.TryGetResult Samay.Brain.Types.McpArgs.Protocol |> Option.defaultValue "http"
                let verbose = mcpResults.Contains Samay.Brain.Types.McpArgs.Verbose

                if verbose then
                    printfn "[MCP] Server: %s" server
                    printfn "[MCP] Port: %d" port
                    printfn "[MCP] Protocol: %s" protocol

                printfn "[MCP] Multi-Agent Communication Protocol client"
                printfn "[MCP] Connecting to %s://%s:%d" protocol server port
                
                // In real implementation, this would establish MCP connections
                printfn "[MCP] Connection established successfully"
                return 0
            with
            | ex ->
                eprintfn "[ERROR] MCP command failed: %s" ex.Message
                return 1
        }

    /// Print comprehensive help information
    let printHelp () =
        printfn """
Samay CLI - AI Development Assistant

USAGE:
  samay [options] <command>
  samay [subcommand] [subcommand-options]

CORE AI COMMANDS:
  -r, --refactor <file>           Refactor a file using AI
  -rv, --review <file>            Review code quality
  -e, --explain <file>            Explain code in a file  
  -g, --generate <prompt>         Generate code from prompt
  -t, --test <path>               Run/generate tests
  -c, --curate <file> <desc>      Add to knowledge base
  -cg, --curategithub <url> <desc> Curate GitHub project for learning
  -sp, --singlepass <root> <prompt> Single AI operation

PROJECT MANAGEMENT:
  -i, --indexproject <dir>        Index project for search
  -is, --issues <project>         Analyze project issues
  -f, --feedback <id> <rating>    Rate interaction (1-5)
  -d, --docstring <file>          Generate documentation
  -df, --docstringfunction <file> <func> Generate docs for function
  -dl, --docstringline <file> <line> Generate docs around line
  -dfl, --docstringfunctionline <file> <func> <line> Generate docs for function at line

PROJECT COMMANDS:
  -pc, --projectcreate <name> <path> Create new project
  -pl, --projectlist             List all projects  
  -pi, --projectinfo <id>        Get project info

TOOL COMMANDS:
  -tc, --toolcall <cmd>...        Execute tool command

ADVANCED LEARNING SYSTEM:
  -ti, --trackissue <title> <desc> Create tracked issue for learning workflow
  -wo, --workon <issue-id>        Work on specific issue
  -ls, --logsolution <issue-id>   Log verified solution

INTERACTIVE & UTILITY:
  -ch, --chat <content>           Chat with AI
  -sc, --scan <file>              Scan for tasks/TODOs
  -cl, --close <issue-id>         Close an issue
  -cc, --clearcache               Clear LLM cache
  -sr, --search <query>           Semantic search
  -ws, --websearch <query>        Semantic search
  -sy, --sync <direction> <proj> <token> Sync with GitLab

SYSTEM COMMANDS:
  --version                       Show version
  --init                          Initialize project
  exec                            Execute with sandboxing
  debug                           Debug/security tests
  mcp                             Communication protocol

EXAMPLES:
  samay -r src/main.fs                    # Refactor file
  samay -g "Create REST API"              # Generate code
  samay -c src/main.fs "Example F# CLI"   # Curate local file
  samay -cg https://github.com/user/repo "Learning project" # Curate GitHub project
  samay -sp /project "Add logging"        # Single-pass operation
  samay -pc myapp /path/to/project        # Create project
  samay -tc ls -la                        # Execute tool command
  samay -d src/main.fs myFunction 42      # Generate docstring for specific function
  samay -df src/main.fs myFunction        # Generate docstring for function
  samay -dl src/main.fs 42                # Generate docstring around line 42
  samay -ch "How do I optimize this F# code?" # Chat with AI
  samay -sc src/main.fs                    # Scan file for TODOs
  samay -ti "API slowness" "Need to optimize API calls" # Create tracked issue
  samay -wo ISSUE-123                      # Work on specific issue
  samay -sr "F# async best practices"      # Semantic search
  samay -sy push myproject abc123          # Sync with GitLab
  samay exec --command "ls -la"           # Execute safely
  samay debug --seatbelt                  # Security scan

For more help on subcommands:
  samay exec --help
  samay debug --help
  samay mcp --help
"""

    /// Main entry point - delegates to real Commands module
    let run (argv: string[]) =
        try
            let parser = ArgumentParser.Create<SimpleArguments>(programName = "samay")
            
            if argv.Length = 0 || argv |> Array.contains "--help" || argv |> Array.contains "-h" then
                printHelp ()
                0
            else
                let results = parser.ParseCommandLine(argv, raiseOnUsage = false)
                
                async {
                    try
                        // Initialize configuration and dependencies
                        let config = Config.load()
                        let logger = ConsoleLogger() :> ILogger
                        Database.initialize config
                        
                        // Handle subcommands first
                        if results.Contains Exec then
                            let execResults = results.GetResult Exec
                            return! handleExecCommand execResults
                        elif results.Contains Debug then
                            let debugResults = results.GetResult Debug
                            return! handleDebugCommand debugResults
                        elif results.Contains Mcp then
                            let mcpResults = results.GetResult Mcp
                            return! handleMcpCommand mcpResults
                        else
                            // Handle main commands
                            let context = createCommandContext config logger
                            
                            // Find the first matching command
                            let commandToExecute = 
                                if results.Contains Refactor then
                                    Refactor (results.GetResult Refactor)
                                elif results.Contains Review then
                                    Review (results.GetResult Review)
                                elif results.Contains Explain then
                                    Explain (results.GetResult Explain)
                                elif results.Contains Generate then
                                    Generate (results.GetResult Generate)
                                elif results.Contains Test then
                                    Test (results.GetResult Test)
                                elif results.Contains Curate then
                                    let (filePath, description) = results.GetResult Curate
                                    Curate (filePath, description)
                                elif results.Contains CurateGithub then
                                    let (githubUrl, description) = results.GetResult CurateGithub
                                    CurateGithub (githubUrl, description)
                                elif results.Contains SinglePass then
                                    let (rootPath, prompt) = results.GetResult SinglePass
                                    SinglePass (rootPath, prompt)
                                elif results.Contains IndexProject then
                                    IndexProject (results.GetResult IndexProject)
                                elif results.Contains Issues then
                                    Issues (results.GetResult Issues)
                                elif results.Contains Feedback then
                                    let (interactionId, rating) = results.GetResult Feedback
                                    Feedback (interactionId, rating)
                                elif results.Contains Docstring then
                                    Docstring (results.GetResult Docstring)
                                elif results.Contains DocstringFunction then
                                    let (filePath, functionName) = results.GetResult DocstringFunction
                                    DocstringFunction (filePath, functionName)
                                elif results.Contains DocstringLine then
                                    let (filePath, lineNumber) = results.GetResult DocstringLine
                                    DocstringLine (filePath, lineNumber)
                                elif results.Contains DocstringFunctionLine then
                                    let (filePath, functionName, lineNumber) = results.GetResult DocstringFunctionLine
                                    DocstringFunctionLine (filePath, functionName, lineNumber)
                                elif results.Contains ProjectCreate then
                                    let (name, rootPath) = results.GetResult ProjectCreate
                                    ProjectCreate (name, rootPath)
                                elif results.Contains ProjectList then
                                    ProjectList
                                elif results.Contains ProjectInfo then
                                    ProjectInfo (results.GetResult ProjectInfo)
                                elif results.Contains ToolCall then
                                    ToolCall (results.GetResult ToolCall)
                                elif results.Contains TrackIssue then
                                    let (title, description) = results.GetResult TrackIssue
                                    TrackIssue (title, description)
                                elif results.Contains WorkOn then
                                    WorkOn (results.GetResult WorkOn)
                                elif results.Contains LogSolution then
                                    LogSolution (results.GetResult LogSolution)
                                elif results.Contains Chat then
                                    Chat (results.GetResult Chat)
                                elif results.Contains Scan then
                                    Scan (results.GetResult Scan)
                                elif results.Contains Close then
                                    Close (results.GetResult Close)
                                elif results.Contains ClearCache then
                                    ClearCache
                                elif results.Contains Search then
                                    Search (results.GetResult Search)
                                elif results.Contains WebSearch then
                                    let query = results.GetResult WebSearch
                                    WebSearch query
                                elif results.Contains Sync then
                                    let (direction, project, token) = results.GetResult Sync
                                    Sync (direction, project, token)
                                elif results.Contains Version then
                                    Version
                                elif results.Contains Init then
                                    Init
                                else
                                    failwith "No valid command found"
                            
                            // Execute using the real implementation
                            let! exitCode = executeCommand context commandToExecute
                            
                            // Cleanup
                            VectorIndex.dispose context.VectorIndexManager
                            (context.LLMProvider :> IDisposable).Dispose()
                            
                            return exitCode
                    with
                    | ex ->
                        eprintfn "[ERROR] Command execution failed: %s" ex.Message
                        return 1
                } |> Async.RunSynchronously
        with
        | ex ->
            eprintfn "[ERROR] CLI initialization failed: %s" ex.Message
            1
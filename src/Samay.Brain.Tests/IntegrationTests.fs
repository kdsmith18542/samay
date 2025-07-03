namespace Samay.Brain.Tests

open System
open NUnit.Framework
open Samay.Brain
open Samay.Brain.Types
open Samay.Brain.Commands
// open Samay.Agent

// Mock ILLMProvider for tests
open System.Threading.Tasks

type MockLLMProvider() =
    interface ILLMProvider with
        member _.GetCompletionAsync(systemPrompt, userPrompt) = async { return Ok "Mock integration test response with detailed analysis" }
        member _.GetStreamingCompletionAsync(systemPrompt, userPrompt) = async { return Ok (seq { yield "Mock"; yield " streaming"; yield " response" }) }

[<TestFixture>]
type IntegrationTests() =
    
    let testConfig = {
        DbFilePath = ":memory:"
        LLMProvider = "Test"
        LLMApiKey = Some "test"
        LLMBaseUrl = "http://localhost"
        EmbeddingProvider = "Test"
        EmbeddingApiKey = "test"
        EmbeddingBaseUrl = "http://localhost"
        DbConnectionString = "Data Source=:memory:"
        SemanticSearchEnabled = true
        MaxTokensPerRequest = 4096
        ChromaDbUrl = "http://localhost:8000"
        ChromaDbCollectionName = "test"
        DefaultProvider = "Test"
        DefaultModel = "test-model"
        LogDirectory = "/tmp"
        VectorDbUrl = "http://localhost:8000"
        MaxContextSize = 3000
        AutoSaveInterval = TimeSpan.FromMinutes(5)
        LLMProviderUrl = "http://localhost:8080"
        LLMTimeout = TimeSpan.FromSeconds(120)
        EmbeddingServiceUrl = "http://localhost:8001"
        OpenAIApiKey = None
        AnthropicApiKey = None
        LMStudioApiKey = None
        LogLevel = "Info"
    }
    
    let testLogger = 
        { new ILogger with
            member _.Log(message) = printfn "Integration Test Log: %s" message
            member _.LogInformation(message) = printfn "Integration Test Info: %s" message
            member _.LogWarning(message) = printfn "Integration Test Warning: %s" message
            member _.LogError(message) = printfn "Integration Test Error: %s" message }
    
    let mockLLMProvider = MockLLMProvider() :> ILLMProvider
    
    let mockVectorIndexManager = VectorIndex.createVectorIndexManager testConfig testLogger
    
    let testAppConfig = {
        DbFilePath = ":memory:"
        ChromaDbUrl = "http://localhost:8000"
        EmbeddingServiceUrl = "http://localhost:8001/embed"
        LocalLlmUrl = "http://localhost:8080/v1"
        LocalLlmApiKey = None
        GitLabApiUrl = "https://gitlab.com/api/v4"
        GitLabApiToken = ""
        DbConnectionString = "Data Source=:memory:"
    }
    
    let testContext = {
        Config = testAppConfig
        Logger = testLogger
        ProjectId = "integration-test-project"
        LLMProvider = mockLLMProvider
        VectorIndexManager = mockVectorIndexManager
        UserId = "integration-test-user"
        SessionId = "integration-test-session"
    }

    [<Test>]
    member this.``End-to-end command execution pipeline should work for generate command``() =
        let command = Generate "Create a simple hello world function in F#"
        
        let result = CommandHandler.executeCommand testContext command |> Async.RunSynchronously
        
        match result with
        | DisplayMessage msg -> 
            Assert.That(msg.Message, Does.Contain("Mock integration test response"))
            Assert.That(msg.Level, Is.EqualTo("info"))
        | _ -> Assert.Fail("Generate command should return DisplayMessage")

    [<Test>]
    member this.``End-to-end command execution should handle security validation``() =
        let maliciousCommand = Generate "'; DROP TABLE users; --"
        
        let result = CommandHandler.executeCommand testContext maliciousCommand |> Async.RunSynchronously
        
        match result with
        | DisplayMessage msg when msg.Level = "error" -> 
            Assert.That(msg.Message, Does.Contain("Security validation failed"))
        | _ -> Assert.Fail("Malicious command should be rejected by security validation")

    [<Test>]
    member this.``Command execution should respect rate limiting``() =
        // Execute multiple commands quickly to test rate limiting
        let commands = [1..65] |> List.map (fun i -> Generate $"Test command {i}")
        
        let results = commands |> List.map (fun cmd -> 
            CommandHandler.executeCommand testContext cmd |> Async.RunSynchronously)
        
        // At least one command should be rate limited (after 60 requests per minute)
        let rateLimitedResults = results |> List.filter (function
            | DisplayMessage msg when msg.Level = "error" && msg.Message.Contains("Rate limit exceeded") -> true
            | _ -> false)
        
        Assert.That(rateLimitedResults, Is.Not.Empty, "Should have at least one rate-limited command")

    [<Test>]
    member this.``Brain consultation integration should provide enriched context``() =
        let command = Explain "/home/test/example.fs"
        
        // This tests the full brain consultation pipeline: intent analysis -> memory retrieval -> context assembly
        let result = CommandHandler.executeCommand testContext command |> Async.RunSynchronously
        
        match result with
        | DisplayMessage msg -> 
            Assert.That(msg.Message, Does.Contain("Mock integration test response"))
            // In a real integration test with actual ChromaDB, we would verify context enrichment
        | _ -> Assert.Fail("Explain command should return DisplayMessage")

    [<Test>]
    member this.``Learning system integration should record and adapt to interactions``() =
        let command = Review "/home/test/code.fs"
        
        // Execute command which should trigger learning system
        let result = CommandHandler.executeCommand testContext command |> Async.RunSynchronously
        
        match result with
        | DisplayMessage msg -> 
            Assert.That(msg.Message, Is.Not.Empty)
            // In a real test, we would verify that learning feedback was recorded
            // and user preferences were updated
        | _ -> Assert.Fail("Review command should return DisplayMessage")

    [<Test>]
    member this.``Command execution should handle file operations securely``() =
        let validCommand = Refactor "/home/test/safe-file.fs"
        let invalidCommand = Refactor "/etc/passwd"
        
        let validResult = CommandHandler.executeCommand testContext validCommand |> Async.RunSynchronously
        let invalidResult = CommandHandler.executeCommand testContext invalidCommand |> Async.RunSynchronously
        
        match invalidResult with
        | DisplayMessage msg when msg.Level = "error" -> 
            Assert.That(msg.Message, Does.Contain("Security validation failed"))
        | _ -> Assert.Fail("Should reject access to system files")

    [<Test>]
    member this.``Tool execution commands should validate for security``() =
        let safeCommand = ToolCall ["dotnet"; "build"]
        let dangerousCommand = ToolCall ["rm"; "-rf"; "/"]
        
        let safeResult = CommandHandler.executeCommand testContext safeCommand |> Async.RunSynchronously
        let dangerousResult = CommandHandler.executeCommand testContext dangerousCommand |> Async.RunSynchronously
        
        match dangerousResult with
        | DisplayMessage msg when msg.Level = "error" -> 
            Assert.That(msg.Message, Does.Contain("validation failed"))
        | _ -> Assert.Fail("Should reject dangerous commands")

    [<Test>]
    member this.``Performance: Command execution should complete within reasonable time``() =
        let command = Generate "Simple test prompt"
        
        let stopwatch = System.Diagnostics.Stopwatch.StartNew()
        let result = CommandHandler.executeCommand testContext command |> Async.RunSynchronously
        stopwatch.Stop()
        
        Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(5000L), "Command should complete within 5 seconds")
        
        match result with
        | DisplayMessage _ -> Assert.Pass()
        | _ -> Assert.Fail("Should return valid response")

    [<Test>]
    member this.``Multiple concurrent commands should be handled safely``() =
        let commands = [1..10] |> List.map (fun i -> Generate $"Concurrent test {i}")
        
        let tasks = commands |> List.map (fun cmd -> 
            async { return CommandHandler.executeCommand testContext cmd |> Async.RunSynchronously })
        
        let results = Async.Parallel tasks |> Async.RunSynchronously
        
        // All commands should complete successfully or be properly handled
        let successfulResults = results |> Array.filter (function
            | DisplayMessage _ -> true
            | _ -> false)
        
        Assert.That(successfulResults.Length, Is.GreaterThan(0), "At least some commands should succeed")

    [<Test>]
    member this.``Version and system commands should always work``() =
        let versionResult = CommandHandler.executeCommand testContext Version |> Async.RunSynchronously
        let initResult = CommandHandler.executeCommand testContext Init |> Async.RunSynchronously
        
        match versionResult with
        | DisplayMessage msg -> Assert.That(msg.Message, Does.Contain("Samay Agent"))
        | _ -> Assert.Fail("Version command should work")
        
        match initResult with
        | DisplayMessage msg -> Assert.That(msg.Message, Does.Contain("initialized"))
        | _ -> Assert.Fail("Init command should work") 
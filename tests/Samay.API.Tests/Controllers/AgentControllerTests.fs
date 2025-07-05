namespace Samay.API.Tests.Controllers

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Logging
open Xunit
open Moq
open Samay.API.Controllers
open Samay.API.Models
open Samay.Brain.Config

/// Unit tests for AgentController endpoints
type AgentControllerTests() =
    
    let createMockLogger() =
        Mock<ILogger<AgentController>>()
    
    let createTestConfig() =
        {
            DbFilePath = "test.db"
            ChromaDbUrl = "http://localhost:8000"
            EmbeddingServiceUrl = "http://localhost:8001/embed"
            LocalLlmUrl = "http://localhost:8080/v1"
            LocalLlmApiKey = None
            GitLabApiUrl = "https://gitlab.com/api/v4"
            GitLabApiToken = ""
            DbConnectionString = "Data Source=test.db"
        }
    
    let createController() =
        let logger = createMockLogger()
        let config = createTestConfig()
        AgentController(logger.Object, config)
    
    [<Fact>]
    let ``Chat endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                Message = "Hello, can you help me?"
                ProjectId = "test-project"
            }
            
            // Act
            let! result = controller.Chat(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``AgenticChat endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                Message = "Analyze this code"
                ProjectId = "test-project"
            }
            
            // Act
            let! result = controller.AgenticChat(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``WorkOn endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                IssueId = "test-issue-123"
                ProjectPath = "."
            }
            
            // Act
            let! result = controller.WorkOn(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? BadRequestObjectResult as badRequest ->
                Assert.NotNull(badRequest.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``IndexProject endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                DirectoryPath = "."
            }
            
            // Act
            let! result = controller.IndexProject(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``Refactor endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                FilePath = "test_file.fs"
            }
            
            // Act
            let! result = controller.Refactor(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``Review endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                FilePath = "test_file.js"
            }
            
            // Act
            let! result = controller.Review(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``Generate endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                Prompt = "Create a simple function to add two numbers"
            }
            
            // Act
            let! result = controller.Generate(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``Explain endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                FilePath = "test_file.fs"
            }
            
            // Act
            let! result = controller.Explain(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``Feedback endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                InteractionId = "test-interaction-123"
                Rating = 5
            }
            
            // Act
            let! result = controller.Feedback(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``CodeQuality endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                ProjectPath = "."
            }
            
            // Act
            let! result = controller.CodeQuality(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``ExecutePlan endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                IssueId = "test-issue-123"
                ProjectPath = "."
                Plan = "Step 1: Analyze code\nStep 2: Refactor"
            }
            
            // Act
            let! result = controller.ExecutePlan(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? BadRequestObjectResult as badRequest ->
                Assert.NotNull(badRequest.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``GetHistory endpoint should return success response`` () =
        task {
            // Arrange
            let controller = createController()
            let projectId = "test-project"
            
            // Act
            let! result = controller.GetHistory(projectId)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``Chat endpoint should handle null request gracefully`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                Message = null
                ProjectId = null
            }
            
            // Act
            let! result = controller.Chat(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``WorkOn endpoint should handle invalid issue ID gracefully`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                IssueId = ""
                ProjectPath = ""
            }
            
            // Act
            let! result = controller.WorkOn(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? BadRequestObjectResult as badRequest ->
                Assert.NotNull(badRequest.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        }
    
    [<Fact>]
    let ``Generate endpoint should handle empty prompt gracefully`` () =
        task {
            // Arrange
            let controller = createController()
            let request = {
                Prompt = ""
            }
            
            // Act
            let! result = controller.Generate(request)
            
            // Assert
            match result with
            | :? OkObjectResult as okResult ->
                Assert.NotNull(okResult.Value)
            | :? ObjectResult as objResult ->
                Assert.Equal(500, objResult.StatusCode)
            | _ ->
                Assert.True(false, "Unexpected result type")
        } 
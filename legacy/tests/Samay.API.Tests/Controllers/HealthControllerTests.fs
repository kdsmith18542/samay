namespace Samay.API.Tests.Controllers

open System
open System.Net
open System.Net.Http
open System.Threading.Tasks
open Xunit
open Xunit.Abstractions
open Samay.API.Tests.Helpers
open Samay.API.Models

/// <summary>
/// Tests for the HealthController API endpoint
/// </summary>
type HealthControllerTests(sharedFixture: IntegrationTestFixture) =
    inherit IntegrationTest(sharedFixture)
    
    [<Fact>]
    member _.``GET /api/health returns 200 OK with health response`` () =
        task {
            // Arrange
            use client = _.Client
            
            // Act
            let! response = client.GetAsync("/api/health")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            
            Assert.NotNull(content)
            Assert.Contains("Healthy", content)
            Assert.Contains("API", content)
            Assert.Contains("Database", content)
            Assert.Contains("TaskEngine", content)
            Assert.Contains("RuleEngine", content)
        }

/// <summary>
/// Tests for ASP.NET Core health check middleware endpoints
/// </summary>
type HealthCheckMiddlewareTests(sharedFixture: IntegrationTestFixture) =
    inherit IntegrationTest(sharedFixture)
    
    [<Fact>]
    member _.``GET /health returns 200 OK with healthy status`` () =
        task {
            // Arrange
            use client = _.Client
            
            // Act
            let! response = client.GetAsync("/health")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            
            Assert.NotNull(content)
            Assert.Contains("Healthy", content)
        }
    
    [<Fact>]
    member _.``GET /health/database returns 200 OK with database status`` () =
        task {
            // Arrange
            use client = _.Client
            
            // Act
            let! response = client.GetAsync("/health/database")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            
            Assert.NotNull(content)
        }
    
    [<Fact>]
    member _.``GET /health/task-engine returns 200 OK with task engine status`` () =
        task {
            // Arrange
            use client = _.Client
            
            // Act
            let! response = client.GetAsync("/health/task-engine")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            
            Assert.NotNull(content)
        }

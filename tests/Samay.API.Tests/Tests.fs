namespace Samay.API.Tests

open System
open System.Net.Http
open Xunit
open Xunit.Abstractions
open Samay.API.Models
open Samay.API.Tests.Helpers

/// <summary>
/// Tests for the HealthController
/// </summary>
type HealthControllerTests(sharedFixture: IntegrationTestFixture) =
    inherit IntegrationTest(sharedFixture)
    
    [<Fact>]
    member _.``GET /health returns 200 OK`` () =
        task {
            // Arrange
            use client = _.Client
            // Act
            let! response = client.GetAsync("/health")
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            Assert.Equal("Healthy", content.Trim('"'))
        }

/// <summary>
/// Tests for the TaskController
/// </summary>
type TaskControllerTests(sharedFixture: IntegrationTestFixture) =
    inherit IntegrationTest(sharedFixture)
    
    [<Fact>]
    member _.``GET /api/tasks returns 200 OK`` () =
        task {
            // Arrange
            use client = _.Client
            // Act
            let! response = client.GetAsync("/api/tasks")
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            Assert.NotNull(content)
        }

/// <summary>
/// Tests for the RuleController
/// </summary>
type RuleControllerTests(sharedFixture: IntegrationTestFixture) =
    inherit IntegrationTest(sharedFixture)
    
    [<Fact>]
    member _.``GET /api/rules returns 200 OK`` () =
        task {
            // Arrange
            use client = _.Client
            // Act
            let! response = client.GetAsync("/api/rules")
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            Assert.NotNull(content)
        }

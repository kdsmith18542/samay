namespace Samay.API.Tests.Controllers

open System
open System.Net
open System.Net.Http
open System.Net.Http.Json
open System.Text
open System.Text.Json
open System.Threading.Tasks
open Xunit
open Xunit.Abstractions
open FSharp.SystemTextJson
open Samay.API.Models
open Samay.API.Tests.Helpers

/// <summary>
/// Tests for the RuleController
/// </summary>
type RuleControllerTests(sharedFixture: IntegrationTestFixture) =
    inherit IntegrationTest(sharedFixture)
    
    // JSON serialization options
    let jsonOptions = JsonSerializerOptions()
    do jsonOptions.Converters.Add(JsonFSharpConverter())
    
    // Sample rule data
    let sampleRule = 
        {|
            Name = "Test Rule"
            Description = "This is a test rule"
            Severity = "warning"
            Expression = "value > 10"
            IsActive = true
            Tags = [| "test"; "validation" |]
        |}
    
    [<Fact>]
    member _.``GET /api/rules returns 200 OK with rules list`` () =
        task {
            // Arrange
            use client = base.Client
            
            // Act
            let! response = client.GetAsync("/api/rules")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            
            let! rules = JsonSerializer.DeserializeAsync<RuleDto[]>(new System.IO.MemoryStream(Encoding.UTF8.GetBytes(content)), jsonOptions)
            Assert.NotNull(rules)
            Assert.True(rules.Length >= 0)
        }
    
    [<Fact>]
    member _.``POST /api/rules creates a new rule and returns 201 Created`` () =
        task {
            // Arrange
            use client = base.Client
            let content = JsonContent.Create(sampleRule, options = jsonOptions)
            
            // Act
            let! response = client.PostAsync("/api/rules", content)
            
            // Assert
            Assert.Equal(HttpStatusCode.Created, response.StatusCode)
            
            let! createdRule = response.Content.ReadFromJsonAsync<RuleDto>(jsonOptions)
            Assert.NotNull(createdRule)
            Assert.Equal(sampleRule.Name, createdRule.Name)
            Assert.Equal(sampleRule.Description, createdRule.Description)
            Assert.Equal(sampleRule.Severity, createdRule.Severity)
            Assert.Equal(sampleRule.Expression, createdRule.Expression)
            Assert.Equal(sampleRule.IsActive, createdRule.IsActive)
            Assert.Equal(sampleRule.Tags, createdRule.Tags)
            
            // Verify location header
            let location = response.Headers.Location
            Assert.NotNull(location)
            
            // Verify the rule can be retrieved
            let! getResponse = client.GetAsync(location)
            getResponse.EnsureSuccessStatusCode() |> ignore
            
            let! fetchedRule = getResponse.Content.ReadFromJsonAsync<RuleDto>(jsonOptions)
            Assert.NotNull(fetchedRule)
            Assert.Equal(createdRule.Id, fetchedRule.Id)
        }
    
    [<Fact>]
    member _.``GET /api/rules/{id} returns 200 OK for existing rule`` () =
        task {
            // Arrange
            use client = base.Client
            
            // First create a rule
            let! createResponse = 
                client.PostAsJsonAsync("/api/rules", sampleRule, jsonOptions)
                
            createResponse.EnsureSuccessStatusCode() |> ignore
            let! createdRule = createResponse.Content.ReadFromJsonAsync<RuleDto>(jsonOptions)
            
            // Act
            let! response = client.GetAsync($"/api/rules/{createdRule.Id}")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! rule = response.Content.ReadFromJsonAsync<RuleDto>(jsonOptions)
            
            Assert.NotNull(rule)
            Assert.Equal(createdRule.Id, rule.Id)
            Assert.Equal(sampleRule.Name, rule.Name)
            Assert.Equal(sampleRule.Expression, rule.Expression)
        }
    
    [<Fact>]
    member _.``GET /api/rules/{id} returns 404 Not Found for non-existent rule`` () =
        task {
            // Arrange
            use client = base.Client
            let nonExistentId = Guid.NewGuid()
            
            // Act
            let! response = client.GetAsync($"/api/rules/{nonExistentId}")
            
            // Assert
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode)
        }
    
    [<Fact>]
    member _.``PUT /api/rules/{id} updates an existing rule`` () =
        task {
            // Arrange
            use client = base.Client
            
            // First create a rule
            let! createResponse = 
                client.PostAsJsonAsync("/api/rules", sampleRule, jsonOptions)
                
            createResponse.EnsureSuccessStatusCode() |> ignore
            let! createdRule = createResponse.Content.ReadFromJsonAsync<RuleDto>(jsonOptions)
            
            // Prepare update
            let updatedRule = 
                {| 
                    createdRule with 
                        Name = "Updated Rule Name"
                        Description = "Updated description"
                        Severity = "error"
                        Expression = "value > 100"
                        IsActive = false
                        Tags = [| "updated"; "test" |]
                |}
            
            // Act
            let! response = 
                client.PutAsJsonAsync($"/api/rules/{createdRule.Id}", updatedRule, jsonOptions)
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            
            // Verify the rule was updated
            let! getResponse = client.GetAsync($"/api/rules/{createdRule.Id}")
            getResponse.EnsureSuccessStatusCode() |> ignore
            
            let! fetchedRule = getResponse.Content.ReadFromJsonAsync<RuleDto>(jsonOptions)
            Assert.NotNull(fetchedRule)
            Assert.Equal(updatedRule.Name, fetchedRule.Name)
            Assert.Equal(updatedRule.Description, fetchedRule.Description)
            Assert.Equal(updatedRule.Severity, fetchedRule.Severity)
            Assert.Equal(updatedRule.Expression, fetchedRule.Expression)
            Assert.Equal(updatedRule.IsActive, fetchedRule.IsActive)
            Assert.Equal(updatedRule.Tags, fetchedRule.Tags)
        }
    
    [<Fact>]
    member _.``DELETE /api/rules/{id} deletes an existing rule`` () =
        task {
            // Arrange
            use client = base.Client
            
            // First create a rule
            let! createResponse = 
                client.PostAsJsonAsync("/api/rules", sampleRule, jsonOptions)
                
            createResponse.EnsureSuccessStatusCode() |> ignore
            let! createdRule = createResponse.Content.ReadFromJsonAsync<RuleDto>(jsonOptions)
            
            // Act - Delete the rule
            let! deleteResponse = client.DeleteAsync($"/api/rules/{createdRule.Id}")
            
            // Assert
            deleteResponse.EnsureSuccessStatusCode() |> ignore
            
            // Verify the rule was deleted
            let! getResponse = client.GetAsync($"/api/rules/{createdRule.Id}")
            Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode)
        }
    
    [<Fact>]
    member _.``POST /api/rules/validate validates rule expression`` () =
        task {
            // Arrange
            use client = base.Client
            let validateRequest = 
                {|
                    Expression = "value > 10"
                    TestValue = 15
                |}
            
            // Act
            let! response = 
                client.PostAsJsonAsync("/api/rules/validate", validateRequest, jsonOptions)
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            
            let! result = response.Content.ReadFromJsonAsync<RuleValidationResult>(jsonOptions)
            Assert.NotNull(result)
            Assert.True(result.IsValid)
            Assert.True(result.Result)
            Assert.Null(result.Error)
        }
    
    [<Fact>]
    member _.``POST /api/rules/validate returns error for invalid expression`` () =
        task {
            // Arrange
            use client = base.Client
            let validateRequest = 
                {|
                    Expression = "invalid expression"
                    TestValue = 15
                |}
            
            // Act
            let! response = 
                client.PostAsJsonAsync("/api/rules/validate", validateRequest, jsonOptions)
            
            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode)
            
            let! result = response.Content.ReadAsStringAsync()
            Assert.NotNull(result)
            
            // Check for validation error details
            Assert.Contains("invalid", result, StringComparison.OrdinalIgnoreCase)
        }

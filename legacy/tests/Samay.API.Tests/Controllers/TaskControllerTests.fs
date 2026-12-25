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
/// Tests for the TaskController
/// </summary>
type TaskControllerTests(sharedFixture: IntegrationTestFixture) =
    inherit IntegrationTest(sharedFixture)
    
    // JSON serialization options
    let jsonOptions = JsonSerializerOptions()
    do jsonOptions.Converters.Add(JsonFSharpConverter())
    
    // Sample task data
    let sampleTask = 
        {|
            Name = "Test Task"
            Description = "This is a test task"
            Priority = "medium"
            Tags = [| "test"; "integration" |]
            DueDate = Some(DateTimeOffset.UtcNow.AddDays(7).Date)
        |}
    
    [<Fact>]
    member _.``GET /api/tasks returns 200 OK with task list`` () =
        task {
            // Arrange
            use client = base.Client
            
            // Act
            let! response = client.GetAsync("/api/tasks")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! content = response.Content.ReadAsStringAsync()
            
            let! tasks = JsonSerializer.DeserializeAsync<TaskDto[]>(new System.IO.MemoryStream(Encoding.UTF8.GetBytes(content)), jsonOptions)
            Assert.NotNull(tasks)
            Assert.True(tasks.Length >= 0)
        }
    
    [<Fact>]
    member _.``POST /api/tasks creates a new task and returns 201 Created`` () =
        task {
            // Arrange
            use client = base.Client
            let content = JsonContent.Create(sampleTask, options = jsonOptions)
            
            // Act
            let! response = client.PostAsync("/api/tasks", content)
            
            // Assert
            Assert.Equal(HttpStatusCode.Created, response.StatusCode)
            
            let! createdTask = response.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            Assert.NotNull(createdTask)
            Assert.Equal(sampleTask.Name, createdTask.Name)
            Assert.Equal(sampleTask.Description, createdTask.Description)
            Assert.Equal(sampleTask.Priority, createdTask.Priority)
            Assert.Equal(sampleTask.Tags, createdTask.Tags)
            
            // Verify location header
            let location = response.Headers.Location
            Assert.NotNull(location)
            base.WriteLine($"Created task at: {location}")
            
            // Verify the task can be retrieved
            let! getResponse = client.GetAsync(location)
            getResponse.EnsureSuccessStatusCode() |> ignore
            
            let! fetchedTask = getResponse.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            Assert.NotNull(fetchedTask)
            Assert.Equal(createdTask.Id, fetchedTask.Id)
        }
    
    [<Fact>]
    member _.``GET /api/tasks/{id} returns 200 OK for existing task`` () =
        task {
            // Arrange
            use client = base.Client
            
            // First create a task
            let! createResponse = 
                client.PostAsJsonAsync("/api/tasks", sampleTask, jsonOptions)
                
            createResponse.EnsureSuccessStatusCode() |> ignore
            let! createdTask = createResponse.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            
            // Act
            let! response = client.GetAsync($"/api/tasks/{createdTask.Id}")
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            let! task = response.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            
            Assert.NotNull(task)
            Assert.Equal(createdTask.Id, task.Id)
            Assert.Equal(sampleTask.Name, task.Name)
            Assert.Equal(sampleTask.Description, task.Description)
        }
    
    [<Fact>]
    member _.``GET /api/tasks/{id} returns 404 Not Found for non-existent task`` () =
        task {
            // Arrange
            use client = base.Client
            let nonExistentId = Guid.NewGuid()
            
            // Act
            let! response = client.GetAsync($"/api/tasks/{nonExistentId}")
            
            // Assert
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode)
        }
    
    [<Fact>]
    member _.``PUT /api/tasks/{id} updates an existing task`` () =
        task {
            // Arrange
            use client = base.Client
            
            // First create a task
            let! createResponse = 
                client.PostAsJsonAsync("/api/tasks", sampleTask, jsonOptions)
                
            createResponse.EnsureSuccessStatusCode() |> ignore
            let! createdTask = createResponse.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            
            // Prepare update
            let updatedTask = 
                {| 
                    createdTask with 
                        Name = "Updated Task Name"
                        Description = "Updated description"
                        Priority = "high"
                        Tags = [| "updated"; "test" |]
                |}
            
            // Act
            let! response = 
                client.PutAsJsonAsync($"/api/tasks/{createdTask.Id}", updatedTask, jsonOptions)
            
            // Assert
            response.EnsureSuccessStatusCode() |> ignore
            
            // Verify the task was updated
            let! getResponse = client.GetAsync($"/api/tasks/{createdTask.Id}")
            getResponse.EnsureSuccessStatusCode() |> ignore
            
            let! fetchedTask = getResponse.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            Assert.NotNull(fetchedTask)
            Assert.Equal(updatedTask.Name, fetchedTask.Name)
            Assert.Equal(updatedTask.Description, fetchedTask.Description)
            Assert.Equal(updatedTask.Priority, fetchedTask.Priority)
            Assert.Equal(updatedTask.Tags, fetchedTask.Tags)
        }
    
    [<Fact>]
    member _.``DELETE /api/tasks/{id} deletes an existing task`` () =
        task {
            // Arrange
            use client = base.Client
            
            // First create a task
            let! createResponse = 
                client.PostAsJsonAsync("/api/tasks", sampleTask, jsonOptions)
                
            createResponse.EnsureSuccessStatusCode() |> ignore
            let! createdTask = createResponse.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            
            // Act - Delete the task
            let! deleteResponse = client.DeleteAsync($"/api/tasks/{createdTask.Id}")
            
            // Assert
            deleteResponse.EnsureSuccessStatusCode() |> ignore
            
            // Verify the task was deleted
            let! getResponse = client.GetAsync($"/api/tasks/{createdTask.Id}")
            Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode)
        }
    
    [<Fact>]
    member _.``POST /api/tasks validates input and returns 400 Bad Request for invalid data`` () =
        task {
            // Arrange
            use client = base.Client
            let invalidTask = 
                {|
                    Name = "" // Name is required
                    Description = ""
                    Priority = "invalid-priority"
                    Tags = [||]
                |}
            
            // Act
            let! response = 
                client.PostAsJsonAsync("/api/tasks", invalidTask, jsonOptions)
            
            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode)
            
            let! error = response.Content.ReadAsStringAsync()
            Assert.NotNull(error)
            
            // Check for validation error details
            Assert.Contains("Name", error)
            Assert.Contains("Priority", error)
        }

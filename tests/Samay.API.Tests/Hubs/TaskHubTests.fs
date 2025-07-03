namespace Samay.API.Tests.Hubs

open System
open System.Net.Http
open System.Net.Http.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR.Client
open Xunit
open Xunit.Abstractions
open FSharp.SystemTextJson
open Samay.API.Tests.Helpers
open Samay.API.Models

/// <summary>
/// Tests for the TaskHub SignalR hub
/// </summary>
type TaskHubTests(sharedFixture: IntegrationTestFixture) =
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
    
    let createHubConnection (baseUrl: string) (hubName: string) =
        let hubUrl = $"{baseUrl}/hubs/{hubName}"
        let connection = (new HubConnectionBuilder())
                            .WithUrl(hubUrl, fun options -> 
                                options.HttpMessageHandlerFactory <- 
                                    fun _ -> collection.Server.CreateHandler())
                            .AddJsonProtocol(fun options ->
                                options.PayloadSerializerOptions <- jsonOptions)
                            .Build()
        
        // Add logging for debugging
        connection.Closed.Add(fun error ->
            if isNull error then
                output.WriteLine("Connection closed")
            else
                output.WriteLine($"Connection closed with error: {error}")
        )
        
        connection
    
    [<Fact>]
    member _.``TaskHub can connect and receive task updates`` () =
        task {
            // Arrange
            use client = base.Client
            let baseUrl = client.BaseAddress.ToString().TrimEnd('/')
            let connection = createHubConnection baseUrl "tasks"
            
            let taskAddedTcs = TaskCompletionSource<string>()
            let taskUpdatedTcs = TaskCompletionSource<string>()
            let taskDeletedTcs = TaskCompletionSource<Guid>()
            
            // Setup handlers for hub methods
            connection.On<string>("TaskAdded", fun taskId ->
                output.WriteLine($"Received TaskAdded: {taskId}")
                taskAddedTcs.SetResult(taskId) |> ignore
            )
            
            connection.On<string>("TaskUpdated", fun taskId ->
                output.WriteLine($"Received TaskUpdated: {taskId}")
                taskUpdatedTcs.SetResult(taskId) |> ignore
            )
            
            connection.On<Guid>("TaskDeleted", fun taskId ->
                output.WriteLine($"Received TaskDeleted: {taskId}")
                taskDeletedTcs.SetResult(taskId) |> ignore
            )
            
            // Act - Start the connection
            do! connection.StartAsync()
            
            // Create a task and verify TaskAdded event
            let! createResponse = 
                client.PostAsJsonAsync("/api/tasks", sampleTask, jsonOptions)
                
            createResponse.EnsureSuccessStatusCode() |> ignore
            let! createdTask = createResponse.Content.ReadFromJsonAsync<TaskDto>(jsonOptions)
            
            // Wait for the TaskAdded event
            let! taskId = taskAddedTcs.Task
            
            // Assert - Verify TaskAdded event
            Assert.Equal(createdTask.Id.ToString(), taskId)
            
            // Update the task and verify TaskUpdated event
            let updatedTask = 
                {| 
                    createdTask with 
                        Name = "Updated Task Name"
                        Description = "Updated description"
                        Priority = "high"
                        Tags = [| "updated"; "test" |]
                |}
            
            let! updateResponse = 
                client.PutAsJsonAsync($"/api/tasks/{createdTask.Id}", updatedTask, jsonOptions)
            
            updateResponse.EnsureSuccessStatusCode() |> ignore
            
            // Wait for the TaskUpdated event
            let! updatedTaskId = taskUpdatedTcs.Task
            
            // Assert - Verify TaskUpdated event
            Assert.Equal(createdTask.Id.ToString(), updatedTaskId)
            
            // Delete the task and verify TaskDeleted event
            let! deleteResponse = client.DeleteAsync($"/api/tasks/{createdTask.Id}")
            deleteResponse.EnsureSuccessStatusCode() |> ignore
            
            // Wait for the TaskDeleted event
            let! deletedTaskId = taskDeletedTcs.Task
            
            // Assert - Verify TaskDeleted event
            Assert.Equal(createdTask.Id, deletedTaskId)
            
            // Cleanup
            do! connection.StopAsync()
            do! connection.DisposeAsync()
        }
    
    [<Fact>]
    member _.``TaskHub can join and leave task group`` () =
        task {
            // Arrange
            use client = base.Client
            let baseUrl = client.BaseAddress.ToString().TrimEnd('/')
            let connection = createHubConnection baseUrl "tasks"
            
            let groupJoinedTcs = TaskCompletionSource<string>()
            let groupLeftTcs = TaskCompletionSource<string>()
            let groupMessageTcs = TaskCompletionSource<string>()
            
            // Setup handlers for hub methods
            connection.On<string>("GroupJoined", fun groupName ->
                output.WriteLine($"Received GroupJoined: {groupName}")
                groupJoinedTcs.SetResult(groupName) |> ignore
            )
            
            connection.On<string>("GroupLeft", fun groupName ->
                output.WriteLine($"Received GroupLeft: {groupName}")
                groupLeftTcs.SetResult(groupName) |> ignore
            )
            
            connection.On<string, string>("ReceiveGroupMessage", fun (groupName, message) ->
                output.WriteLine($"Received message in group {groupName}: {message}")
                groupMessageTcs.SetResult($"{groupName}:{message}") |> ignore
            )
            
            // Act - Start the connection
            do! connection.StartAsync()
            
            // Join a group
            let groupName = "test-group"
            do! connection.InvokeAsync("JoinGroup", groupName)
            
            // Wait for the GroupJoined event
            let! joinedGroup = groupJoinedTcs.Task
            
            // Assert - Verify GroupJoined event
            Assert.Equal(groupName, joinedGroup)
            
            // Send a message to the group
            let message = "Hello, group!"
            do! connection.InvokeAsync("SendToGroup", groupName, message)
            
            // Wait for the ReceiveGroupMessage event
            let! receivedMessage = groupMessageTcs.Task
            
            // Assert - Verify message was received
            Assert.Equal($"{groupName}:{message}", receivedMessage)
            
            // Reset the completion source for the next message
            groupMessageTcs <- TaskCompletionSource<string>()
            
            // Leave the group
            do! connection.InvokeAsync("LeaveGroup", groupName)
            
            // Wait for the GroupLeft event
            let! leftGroup = groupLeftTcs.Task
            
            // Assert - Verify GroupLeft event
            Assert.Equal(groupName, leftGroup)
            
            // Cleanup
            do! connection.StopAsync()
            do! connection.DisposeAsync()
        }

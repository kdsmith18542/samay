namespace Samay.API.Tests.Helpers

open System
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open System.Text.Json
open System.Threading.Tasks
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Mvc.Testing
open Microsoft.AspNetCore.TestHost
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open Xunit

/// <summary>
/// Factory for creating test servers and HTTP clients
/// </summary>
type TestServerFactory() =
    static let createHostBuilder (args: string[]) =
        Host.CreateDefaultBuilder(args)
            .ConfigureWebHostDefaults(fun webBuilder ->
                webBuilder
                    .UseStartup<Samay.API.Startup>()
                    .UseTestServer()
                    .UseEnvironment("Test")
                |> ignore
            )
    
    static member CreateHost() =
        WebApplicationFactory<Samay.API.Startup>()
            .WithWebHostBuilder(fun builder ->
                builder
                    .UseTestServer()
                    .UseEnvironment("Test")
                    .ConfigureAppConfiguration(fun context config ->
                        config.AddJsonFile("appsettings.Test.json", true)
                              .AddEnvironmentVariables()
                        |> ignore
                    )
                |> ignore
            )
    
    /// <summary>
    /// Creates an HTTP client with default configuration
    /// </summary>
    static member CreateDefaultClient() =
        let factory = TestServerFactory.CreateHost()
        factory.Server.AllowSynchronousIO <- true
        factory.CreateClient()
    
    /// <summary>
    /// Creates an HTTP client with a JWT token for authentication
    /// </summary>
    static member CreateAuthenticatedClient(token: string) =
        let client = TestServerFactory.CreateDefaultClient()
        client.DefaultRequestHeaders.Authorization <- AuthenticationHeaderValue("Bearer", token)
        client

/// <summary>
/// Common test assertions
/// </summary>
[<AutoOpen>]
module Assertions =
    /// <summary>
    /// Asserts that an async computation completes successfully
    /// </summary>
    let asyncAssert (computation: Async<'T>) : 'T =
        Async.RunSynchronously(computation)
    
    /// <summary>
    /// Asserts that a task completes successfully and returns its result
    /// </summary>
    let taskAssert (task: Task<'T>) : 'T =
        task.Result
    
    /// <summary>
    /// Asserts that a task completes successfully
    /// </summary>
    let taskAssert' (task: Task) : unit =
        task.Wait()
    
    /// <summary>
    /// Asserts that a condition is true
    /// </summary>
    let assertTrue condition message =
        Assert.True(condition, message)
    
    /// <summary>
    /// Asserts that a condition is false
    /// </summary>
    let assertFalse condition message =
        Assert.False(condition, message)
    
    /// <summary>
    /// Asserts that two values are equal
    /// </summary>
    let assertEqual expected actual message =
        Assert.Equal(expected, actual)
    
    /// <summary>
    /// Asserts that a value is not null
    /// </summary>
    let assertNotNull value message =
        Assert.NotNull(value, message)
    
    /// <summary>
    /// Asserts that a value is null
    /// </summary>
    let assertNull value message =
        Assert.Null(value, message)

/// <summary>
/// HTTP request helpers
/// </summary>
[<AutoOpen>]
module HttpHelpers =
    open System.Net
    
    /// <summary>
    /// Creates an HTTP request message with the specified method, URL, and optional content
    /// </summary>
    let createRequest (method: HttpMethod) (url: string) (content: HttpContent option) =
        let request = new HttpRequestMessage(method, url)
        match content with
        | Some c -> request.Content <- c
        | None -> ()
        request
    
    /// <summary>
    /// Creates a JSON content object from the specified value
    /// </summary>
    let jsonContent (value: 'T) =
        let json = JsonSerializer.Serialize(value)
        new StringContent(json, Encoding.UTF8, "application/json")
    
    /// <summary>
    /// Deserializes the response content to the specified type
    /// </summary>
    let deserializeResponse<'T> (response: HttpResponseMessage) =
        task {
            let! content = response.Content.ReadAsStringAsync()
            return JsonSerializer.Deserialize<'T>(content)
        }
    
    /// <summary>
    /// Asserts that the response has the specified status code
    /// </summary>
    let assertStatusCode (expected: HttpStatusCode) (response: HttpResponseMessage) =
        Assert.Equal(expected, response.StatusCode)
        response
    
    /// <summary>
    /// Asserts that the response is successful (2xx status code)
    /// </summary>
    let assertSuccess (response: HttpResponseMessage) =
        response.EnsureSuccessStatusCode() |> ignore
        response

/// <summary>
/// Test data generators
/// </summary>
[<AutoOpen>]
module TestData =
    open Bogus
    
    /// <summary>
    /// Creates a Faker instance with the specified locale
    /// </summary>
    let createFaker locale = Faker(locale)
    
    /// <summary>
    /// Generates a random task for testing
    /// </summary>
    let generateTask (faker: Faker) =
        {|
            Name = faker.Lorem.Sentence(3)
            Description = faker.Lorem.Paragraph()
            Priority = faker.PickRandom(["low"; "medium"; "high"])
            Tags = faker.Random.WordsArray(1, 5)
        |}
    
    /// <summary>
    /// Generates a random rule for testing
    /// </summary>
    let generateRule (faker: Faker) =
        {|
            Name = faker.Lorem.Sentence(3)
            Description = faker.Lorem.Paragraph()
            Severity = faker.PickRandom(["info"; "warning"; "error"])
            Expression = $"value > {faker.Random.Int(0, 100)}"
        |}

/// <summary>
/// Test fixture for integration tests
/// </summary>
type IntegrationTestFixture() =
    let factory = TestServerFactory.CreateHost()
    
    /// <summary>
    /// Gets the test server
    /// </summary>
    member _.Server = factory.Server
    
    /// <summary>
    /// Creates a new HTTP client
    /// </summary>
    member _.CreateClient() = factory.CreateClient()
    
    /// <summary>
    /// Creates a new authenticated HTTP client
    /// </summary>
    member _.CreateAuthenticatedClient(token: string) =
        let client = factory.CreateClient()
        client.DefaultRequestHeaders.Authorization <- AuthenticationHeaderValue("Bearer", token)
        client
    
    interface IDisposable with
        member _.Dispose() =
            factory.Dispose()

/// <summary>
/// Base class for integration tests
/// </summary>
[<Collection("IntegrationTests")>]
type IntegrationTest(sharedFixture: IntegrationTestFixture) =
    let client = sharedFixture.CreateClient()
    
    /// <summary>
    /// Gets the HTTP client
    /// </summary>
    member _.Client = client
    
    /// <summary>
    /// Creates a new authenticated HTTP client
    /// </summary>
    member _.CreateAuthenticatedClient(token: string) =
        sharedFixture.CreateAuthenticatedClient(token)

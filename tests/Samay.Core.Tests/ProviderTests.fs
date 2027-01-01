module Samay.Core.Tests.ProviderTests

open System
open System.Net
open System.Net.Http
open System.Text
open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Providers
open Samay.Agent

type private StubHandler(handler: HttpRequestMessage -> HttpResponseMessage) =
    inherit HttpMessageHandler()
    override _.SendAsync(request: HttpRequestMessage, _ct: CancellationToken) : Task<HttpResponseMessage> =
        Task.FromResult(handler request)

let private jsonResponse (status: HttpStatusCode) (body: string) =
    let r = new HttpResponseMessage(status)
    r.Content <- new StringContent(body, Encoding.UTF8, "application/json")
    r

let private chatRequest = {
    Messages = [ { Role = "system"; Content = "sys" }; { Role = "user"; Content = "hi" } ]
    Tools = []
    Temperature = 0.2
    MaxTokens = Some 64
}

[<Fact>]
let ``OpenAiCompatibleClient posts OpenAI format and parses content`` () : Task = task {
    let mutable capturedUri : Uri = null
    let mutable capturedAuth : string = null
    let mutable capturedBody : string = null
    let handler = new StubHandler(fun req ->
        capturedUri <- req.RequestUri
        capturedAuth <- if isNull req.Headers.Authorization then null else req.Headers.Authorization.ToString()
        capturedBody <- req.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        jsonResponse HttpStatusCode.OK """{"model":"m1","choices":[{"message":{"role":"assistant","content":"hello from model"}}]}""")
    let client = new HttpClient(handler)
    let llm = OpenAiCompatibleClient("http://localhost:8080/v1", "test-model", apiKey = "secret", httpClient = client) :> ILLMClient
    let! resp = llm.CompleteAsync(chatRequest, CancellationToken.None)
    Assert.Equal("hello from model", resp.Content)
    Assert.Equal("m1", resp.Model)
    Assert.Equal("http://localhost:8080/v1/chat/completions", capturedUri.ToString())
    Assert.Equal("Bearer secret", capturedAuth)
    Assert.Contains("\"model\":\"test-model\"", capturedBody)
    Assert.Contains("\"max_tokens\":64", capturedBody)
    Assert.Contains("\"role\":\"user\"", capturedBody)
}

[<Fact>]
let ``OpenAiCompatibleClient throws ProviderException on HTTP error`` () : Task = task {
    let handler = new StubHandler(fun _ -> jsonResponse HttpStatusCode.InternalServerError "boom")
    let client = new HttpClient(handler)
    let llm = OpenAiCompatibleClient("http://localhost:8080/v1", "m", httpClient = client) :> ILLMClient
    let! ex = Assert.ThrowsAsync<ProviderException>(fun () -> llm.CompleteAsync(chatRequest, CancellationToken.None))
    Assert.Contains("500", ex.Message)
}

[<Fact>]
let ``AnthropicClient splits system prompt and parses text blocks`` () : Task = task {
    let mutable capturedBody : string = null
    let handler = new StubHandler(fun req ->
        capturedBody <- req.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        jsonResponse HttpStatusCode.OK """{"model":"claude-test","content":[{"type":"text","text":"hello "},{"type":"text","text":"world"}]}""")
    let client = new HttpClient(handler)
    let llm = AnthropicClient("https://api.anthropic.com/v1", "claude-test", "key", httpClient = client) :> ILLMClient
    let! resp = llm.CompleteAsync(chatRequest, CancellationToken.None)
    Assert.Equal("hello world", resp.Content)
    Assert.Contains("\"system\":\"sys\"", capturedBody)
    Assert.Contains("\"model\":\"claude-test\"", capturedBody)
}

[<Fact>]
let ``HttpEmbeddingClient parses and orders embeddings`` () : Task = task {
    let handler = new StubHandler(fun _ ->
        jsonResponse HttpStatusCode.OK """{"data":[{"index":1,"embedding":[0.0,1.0]},{"index":0,"embedding":[1.0,0.0]}]}""")
    let client = new HttpClient(handler)
    let embedder = HttpEmbeddingClient("http://localhost:8003/v1", "embed-model", 2, httpClient = client) :> IEmbeddingClient
    let! vectors = embedder.EmbedAsync([ "first"; "second" ], CancellationToken.None)
    Assert.Equal(2, vectors.Length)
    Assert.Equal<float32>([| 1.0f; 0.0f |], vectors.[0])
    Assert.Equal<float32>([| 0.0f; 1.0f |], vectors.[1])
    Assert.Equal(2, embedder.Dimensions)
}

[<Fact>]
let ``offline mode rejects non-local providers`` () =
    let remote : ProviderConfig = {
        Kind = "openai-compatible"
        BaseUrl = "https://api.openai.com/v1"
        Model = "gpt"
        ApiKey = Some "k"
        Temperature = 0.2
        MaxTokens = None
    }
    Assert.Throws<InvalidOperationException>(fun () -> SamayAgent.createLlm remote true |> ignore) |> ignore
    let local = SamayAgent.createLlm { remote with BaseUrl = "http://localhost:8080/v1" } true
    Assert.Equal("gpt", local.Model)
    let anthropic : ProviderConfig = { remote with Kind = "anthropic"; BaseUrl = "https://api.anthropic.com/v1" }
    Assert.Throws<InvalidOperationException>(fun () -> SamayAgent.createLlm anthropic true |> ignore) |> ignore
    let mock = SamayAgent.createLlm { remote with Kind = "mock"; Model = "mock" } true
    Assert.Equal("mock", mock.Model)

[<Fact>]
let ``embedder defaults to the offline local neural embedder`` () =
    let cfg = Config.defaults ()
    let embedder = SamayAgent.createEmbedder cfg
    Assert.Equal(64, embedder.Dimensions)
    let hashConfig : EmbeddingConfig = { Kind = "hash"; BaseUrl = ""; Model = ""; ApiKey = None; Dimensions = 256 }
    Assert.Equal(256, (SamayAgent.createEmbedder { cfg with Embeddings = Some hashConfig }).Dimensions)
    let remote : EmbeddingConfig = { Kind = "http"; BaseUrl = "https://api.openai.com/v1"; Model = "text-embedding-3-small"; ApiKey = Some "k"; Dimensions = 1536 }
    Assert.Throws<InvalidOperationException>(fun () -> SamayAgent.createEmbedder { cfg with Offline = true; Embeddings = Some remote } |> ignore) |> ignore

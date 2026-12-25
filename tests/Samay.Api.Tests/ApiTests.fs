module Samay.Api.Tests.ApiTests

open System
open System.IO
open System.Net
open System.Net.Http
open System.Text
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting.Server
open Microsoft.AspNetCore.Hosting.Server.Features
open Microsoft.Extensions.DependencyInjection
open Xunit
open Samay.Core
open Samay.Memory
open Samay.Providers
open Samay.Tools
open Samay.Agent
open Samay.Api

let private tempDir label =
    let dir = Path.Combine(Path.GetTempPath(), "samay-api-" + label + "-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    dir

let private baseConfig (workspace: string) : SamayConfig =
    let cfg = Samay.Core.Config.defaults ()
    { cfg with
        DbPath = Path.Combine(tempDir "db", "samay.db")
        Offline = true
        Provider = { cfg.Provider with Kind = "mock"; Model = "mock"; ApiKey = None }
        Server = {
            cfg.Server with
                BindAddress = "127.0.0.1"
                Port = 0
                RequireAuth = true
                ApiKeys = [ "test-key" ]
                AllowedRoots = [ workspace ]
                AllowWrite = false
                AllowShell = false
        } }

let private buildAgent (cfg: SamayConfig) : SamayAgent =
    let store = SqliteMemoryStore(cfg.DbPath, HashEmbedder() :> IEmbeddingClient)
    let memory = store :> IMemoryStore
    let learning = store :> ILearningStore
    let audit = store :> IAuditLog
    memory.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
    let llm = MockLlmClient.Final("API answer: 42") :> ILLMClient
    let tools = ToolRegistry(DefaultTools.forPolicy false false @ MemoryTools.create memory learning)
    SamayAgent.createWith cfg llm memory learning audit tools

let private withServer (cfg: SamayConfig) (agent: SamayAgent) (test: string -> HttpClient -> Task) : Task = task {
    let app = Server.createApp cfg agent (Some "http://127.0.0.1:0")
    do! app.StartAsync()
    let baseUrl =
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses
        |> Seq.head
    use client = new HttpClient()
    try
        do! test baseUrl client
    finally
        app.StopAsync().GetAwaiter().GetResult()
        app.DisposeAsync().AsTask().GetAwaiter().GetResult()
}

let private postJson (client: HttpClient) (url: string) (apiKey: string option) (json: string) : Task<HttpResponseMessage> = task {
    use req = new HttpRequestMessage(HttpMethod.Post, url)
    req.Content <- new StringContent(json, Encoding.UTF8, "application/json")
    match apiKey with
    | Some k -> req.Headers.TryAddWithoutValidation("X-API-Key", k) |> ignore
    | None -> ()
    let! resp = client.SendAsync(req)
    return resp
}

let private getWithKey (client: HttpClient) (url: string) (apiKey: string) : Task<HttpResponseMessage> = task {
    use req = new HttpRequestMessage(HttpMethod.Get, url)
    req.Headers.TryAddWithoutValidation("X-API-Key", apiKey) |> ignore
    let! resp = client.SendAsync(req)
    return resp
}

[<Fact>]
let ``health endpoint is open and reports auth required`` () : Task =
    let workspace = tempDir "health"
    let cfg = baseConfig workspace
    let agent = buildAgent cfg
    withServer cfg agent (fun baseUrl client -> task {
        let! resp = client.GetAsync(baseUrl + "/health")
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode)
        let! body = resp.Content.ReadAsStringAsync()
        Assert.Contains("\"status\":\"ok\"", body)
        Assert.Contains("\"offline\":true", body)
        Assert.Contains("\"authRequired\":true", body)
    })

[<Fact>]
let ``protected endpoints reject missing and invalid api keys`` () : Task =
    let workspace = tempDir "auth"
    let cfg = baseConfig workspace
    let agent = buildAgent cfg
    withServer cfg agent (fun baseUrl client -> task {
        let! noKey = client.GetAsync(baseUrl + "/api/audit")
        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode)
        let! wrongKey = getWithKey client (baseUrl + "/api/audit") "wrong-key"
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKey.StatusCode)
        let! goodKey = getWithKey client (baseUrl + "/api/audit") "test-key"
        Assert.Equal(HttpStatusCode.OK, goodKey.StatusCode)
    })

[<Fact>]
let ``memory endpoints roundtrip with api key`` () : Task =
    let workspace = tempDir "memory"
    let cfg = baseConfig workspace
    let agent = buildAgent cfg
    withServer cfg agent (fun baseUrl client -> task {
        let storeJson = """{"projectId":"p1","title":"DB choice","content":"We use SQLite with WAL mode for the Brain store.","tags":["db"]}"""
        let! storeResp = postJson client (baseUrl + "/api/memory") (Some "test-key") storeJson
        Assert.Equal(HttpStatusCode.Created, storeResp.StatusCode)
        let! storeBody = storeResp.Content.ReadAsStringAsync()
        Assert.Contains("DB choice", storeBody)

        // Bearer token must work as well
        use searchReq = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/memory/search")
        searchReq.Content <- new StringContent("""{"projectId":"p1","query":"which database"}""", Encoding.UTF8, "application/json")
        searchReq.Headers.Authorization <- System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "test-key")
        let! searchResp = client.SendAsync(searchReq)
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode)
        let! searchBody = searchResp.Content.ReadAsStringAsync()
        Assert.Contains("DB choice", searchBody)

        let! recentResp = getWithKey client (baseUrl + "/api/memory/recent?projectId=p1") "test-key"
        Assert.Equal(HttpStatusCode.OK, recentResp.StatusCode)
        let! recentBody = recentResp.Content.ReadAsStringAsync()
        Assert.Contains("DB choice", recentBody)
    })

[<Fact>]
let ``ask endpoint runs the agent inside the allowed workspace`` () : Task =
    let workspace = tempDir "ask"
    let cfg = baseConfig workspace
    let agent = buildAgent cfg
    withServer cfg agent (fun baseUrl client -> task {
        let body = sprintf """{"prompt":"hello","workingDirectory":"%s"}""" (workspace.Replace("\\", "\\\\"))
        let! resp = postJson client (baseUrl + "/api/agent/ask") (Some "test-key") body
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode)
        let! text = resp.Content.ReadAsStringAsync()
        Assert.Contains("API answer: 42", text)
        Assert.Contains("\"succeeded\":true", text)
    })

[<Fact>]
let ``ask endpoint rejects working directories outside allowed roots`` () : Task =
    let workspace = tempDir "escape"
    let cfg = baseConfig workspace
    let agent = buildAgent cfg
    withServer cfg agent (fun baseUrl client -> task {
        let outside = Path.GetTempPath().Replace("\\", "\\\\")
        let body = sprintf """{"prompt":"hello","workingDirectory":"%s"}""" outside
        let! resp = postJson client (baseUrl + "/api/agent/ask") (Some "test-key") body
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode)
        let! text = resp.Content.ReadAsStringAsync()
        Assert.Contains("outside the configured allowed roots", text)
    })

[<Fact>]
let ``audit log captures authorized and unauthorized requests`` () : Task =
    let workspace = tempDir "audit"
    let cfg = baseConfig workspace
    let agent = buildAgent cfg
    withServer cfg agent (fun baseUrl client -> task {
        let! _ = postJson client (baseUrl + "/api/memory") None """{"title":"x","content":"y"}"""
        let! _ = postJson client (baseUrl + "/api/memory") (Some "test-key") """{"title":"x","content":"y"}"""
        let! auditResp = getWithKey client (baseUrl + "/api/audit") "test-key"
        Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode)
        let! body = auditResp.Content.ReadAsStringAsync()
        Assert.Contains("unauthorized", body)
        Assert.Contains("POST /api/memory", body)
        Assert.Contains("key:", body)
        Assert.Contains("\"outcome\":\"201\"", body)
    })

[<Fact>]
let ``non-loopback binds require api keys at startup`` () =
    let workspace = tempDir "bind"
    let cfg = baseConfig workspace
    let openCfg =
        { cfg with
            Server = { cfg.Server with BindAddress = "0.0.0.0"; RequireAuth = false; ApiKeys = [] } }
    let agent = buildAgent cfg
    Assert.Throws<InvalidOperationException>(fun () -> Server.createApp openCfg agent None |> ignore) |> ignore

[<Fact>]
let ``workflows and failures endpoints work`` () : Task =
    let workspace = tempDir "learning"
    let cfg = baseConfig workspace
    let agent = buildAgent cfg
    withServer cfg agent (fun baseUrl client -> task {
        let wfJson = """{"projectId":"p1","title":"Fix pytest fixtures","description":"flaky tests","plan":"scope fixtures per test","result":"stable"}"""
        let! wfResp = postJson client (baseUrl + "/api/workflows") (Some "test-key") wfJson
        Assert.Equal(HttpStatusCode.Created, wfResp.StatusCode)
        let! searchResp = postJson client (baseUrl + "/api/workflows/search") (Some "test-key") """{"projectId":"p1","query":"flaky pytest"}"""
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode)
        let! searchBody = searchResp.Content.ReadAsStringAsync()
        Assert.Contains("Fix pytest fixtures", searchBody)
        let failJson = """{"projectId":"p1","title":"Nope","description":"tried X","error":"boom","attempt":"cmd"}"""
        let! failResp = postJson client (baseUrl + "/api/failures") (Some "test-key") failJson
        Assert.Equal(HttpStatusCode.Created, failResp.StatusCode)
        let! listResp = getWithKey client (baseUrl + "/api/failures?projectId=p1") "test-key"
        let! listBody = listResp.Content.ReadAsStringAsync()
        Assert.Contains("Nope", listBody)
    })

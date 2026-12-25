module Samay.Core.Tests.ConfigTests

open System
open System.IO
open Xunit
open Samay.Core

let private tempFile () =
    Path.Combine(Path.GetTempPath(), "samay-config-" + Guid.NewGuid().ToString("N") + ".json")

[<Fact>]
let ``defaults are local-first`` () =
    let cfg = Config.defaults ()
    Assert.Equal("openai-compatible", cfg.Provider.Kind)
    Assert.Equal("http://localhost:8080/v1", cfg.Provider.BaseUrl)
    Assert.Equal("127.0.0.1", cfg.Server.BindAddress)
    Assert.Equal(5000, cfg.Server.Port)
    Assert.False(cfg.Server.AllowShell)
    Assert.Equal(8, cfg.Agent.MaxSteps)
    Assert.True(cfg.Embeddings.IsNone)

[<Fact>]
let ``isLoopbackUrl detects local and remote hosts`` () =
    Assert.True(Config.isLoopbackUrl "http://localhost:8080/v1")
    Assert.True(Config.isLoopbackUrl "http://127.0.0.1:5000")
    Assert.True(Config.isLoopbackUrl "http://[::1]:8080")
    Assert.False(Config.isLoopbackUrl "https://api.openai.com/v1")
    Assert.False(Config.isLoopbackUrl "http://192.168.1.20:8080/v1")

[<Fact>]
let ``config file is merged over defaults`` () =
    let path = tempFile ()
    try
        File.WriteAllText(path, """{ "Agent": { "MaxSteps": 3 }, "Provider": { "Model": "qwen3-coder" }, "Server": { "ApiKeys": ["abc"] } }""")
        let cfg = Config.load (Some path)
        Assert.Equal(3, cfg.Agent.MaxSteps)
        Assert.Equal("qwen3-coder", cfg.Provider.Model)
        Assert.Equal("http://localhost:8080/v1", cfg.Provider.BaseUrl)
        Assert.Equal(5000, cfg.Server.Port)
        Assert.Equal<string list>([ "abc" ], cfg.Server.ApiKeys)
    finally
        File.Delete path

[<Fact>]
let ``config save and load roundtrips`` () =
    let path = tempFile ()
    try
        let cfg = Config.defaults ()
        let customized =
            { cfg with
                Offline = true
                Provider = { cfg.Provider with Model = "my-model"; MaxTokens = Some 2048 }
                Agent = { cfg.Agent with MaxSteps = 12 }
                Server = { cfg.Server with Port = 6000; AllowShell = true } }
        Config.save path customized
        let loaded = Config.load (Some path)
        Assert.True(loaded.Offline)
        Assert.Equal("my-model", loaded.Provider.Model)
        Assert.Equal(Some 2048, loaded.Provider.MaxTokens)
        Assert.Equal(12, loaded.Agent.MaxSteps)
        Assert.Equal(6000, loaded.Server.Port)
        Assert.True(loaded.Server.AllowShell)
    finally
        File.Delete path

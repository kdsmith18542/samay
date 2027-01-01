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
    Assert.False(cfg.Tools.AllowWrite)
    Assert.False(cfg.Tools.AllowShell)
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
        File.WriteAllText(path, """{ "Agent": { "MaxSteps": 3 }, "Provider": { "Model": "qwen3-coder" }, "Tools": { "AllowShell": true } }""")
        let cfg = Config.load (Some path)
        Assert.Equal(3, cfg.Agent.MaxSteps)
        Assert.Equal("qwen3-coder", cfg.Provider.Model)
        Assert.Equal("http://localhost:8080/v1", cfg.Provider.BaseUrl)
        Assert.False(cfg.Tools.AllowWrite)
        Assert.True(cfg.Tools.AllowShell)
    finally
        File.Delete path

[<Fact>]
let ``partial embeddings config is filled with defaults`` () =
    let path = tempFile ()
    try
        File.WriteAllText(path, """{ "Embeddings": { "Kind": "hash" } }""")
        let cfg = Config.load (Some path)
        Assert.True(cfg.Embeddings.IsSome)
        let embeddings = cfg.Embeddings.Value
        Assert.Equal("hash", embeddings.Kind)
        Assert.False(String.IsNullOrWhiteSpace embeddings.BaseUrl)
        Assert.Equal(384, embeddings.Dimensions)
        Assert.True(embeddings.ApiKey.IsNone)
    finally
        File.Delete path

[<Fact>]
let ``embeddings kind env selects the embedder`` () =
    let previous = Environment.GetEnvironmentVariable("SAMAY_EMBEDDINGS_KIND")
    let path = tempFile ()
    try
        Environment.SetEnvironmentVariable("SAMAY_EMBEDDINGS_KIND", "hash")
        let cfg = Config.load (Some path)
        Assert.True(cfg.Embeddings.IsSome)
        Assert.Equal("hash", cfg.Embeddings.Value.Kind)
    finally
        Environment.SetEnvironmentVariable("SAMAY_EMBEDDINGS_KIND", previous)
        if File.Exists path then File.Delete path

[<Fact>]
let ``stats window parses durations and dates`` () =
    let now = DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero)
    match StatsWindow.parseSince now "7d" with
    | Ok date -> Assert.Equal(now.AddDays(-7.0), date)
    | Error message -> Assert.Fail(message)
    match StatsWindow.parseSince now "2w" with
    | Ok date -> Assert.Equal(now.AddDays(-14.0), date)
    | Error message -> Assert.Fail(message)
    match StatsWindow.parseSince now "24h" with
    | Ok date -> Assert.Equal(now.AddHours(-24.0), date)
    | Error message -> Assert.Fail(message)
    match StatsWindow.parseSince now "2027-01-01" with
    | Ok date -> Assert.Equal(DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), date)
    | Error message -> Assert.Fail(message)
    Assert.True((StatsWindow.parseSince now "nope").IsError)
    Assert.True((StatsWindow.parseSince now "").IsError)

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
                Tools = { AllowWrite = true; AllowShell = false } }
        Config.save path customized
        let loaded = Config.load (Some path)
        Assert.True(loaded.Offline)
        Assert.Equal("my-model", loaded.Provider.Model)
        Assert.Equal(Some 2048, loaded.Provider.MaxTokens)
        Assert.Equal(12, loaded.Agent.MaxSteps)
        Assert.True(loaded.Tools.AllowWrite)
        Assert.False(loaded.Tools.AllowShell)
    finally
        File.Delete path

[<Fact>]
let ``a new config file never replaces an existing one`` () =
    let path = Path.Combine(Path.GetTempPath(), "samay-new-" + Guid.NewGuid().ToString("N"), "config.json")
    Assert.True(Config.trySaveNew path (Config.defaults ()))
    Assert.Equal("local-model", (Config.load (Some path)).Provider.Model)
    for existing in [ """{"provider":{"apiKey":"keep-me"}}"""; "not JSON"; "" ] do
        File.WriteAllText(path, existing)
        Assert.False(Config.trySaveNew path (Config.defaults ()))
        Assert.Equal(existing, File.ReadAllText path)

[<Fact>]
let ``temperature and the longest answer come from the environment, and bad values are ignored`` () =
    let names = [ "SAMAY_TEMPERATURE"; "SAMAY_MAX_TOKENS" ]
    let previous = names |> List.map Environment.GetEnvironmentVariable
    let load temperature maxTokens =
        List.iter2 (fun (name: string) (value: string) -> Environment.SetEnvironmentVariable(name, value)) names [ temperature; maxTokens ]
        let provider = (Config.load (Some (tempFile ()))).Provider
        provider.Temperature, provider.MaxTokens
    try
        Assert.Equal((0.7, Some 300), load "0.7" "300")
        Assert.Equal((0.2, None), load null null)
        for bad in [ "warm"; "NaN"; "Infinity"; "-1" ] do
            Assert.Equal((0.2, None), load bad "-5")
    finally
        List.iter2 (fun (name: string) (value: string) -> Environment.SetEnvironmentVariable(name, value)) names previous

[<Fact>]
let ``settings files are for the current user only when they are new or hold an API key`` () =
    if not (OperatingSystem.IsWindows()) then
        let ownerOnly = UnixFileMode.UserRead ||| UnixFileMode.UserWrite
        let readable = ownerOnly ||| UnixFileMode.GroupRead ||| UnixFileMode.OtherRead
        for write in [ (fun path cfg -> Assert.True(Config.trySaveNew path cfg)); Config.save ] do
            let path = tempFile ()
            try
                write path (Config.defaults ())
                Assert.Equal(ownerOnly, File.GetUnixFileMode path)
            finally
                File.Delete path
        for text, expected in
            [ """{"provider":{"apiKey":"k"}}""", ownerOnly
              """{"embeddings":{"apiKey":"k"}}""", ownerOnly
              """{"provider":{"model":"m"}}""", readable ] do
            let path = tempFile ()
            try
                File.WriteAllText(path, text)
                File.SetUnixFileMode(path, readable)
                Config.load (Some path) |> ignore
                Assert.Equal(expected, File.GetUnixFileMode path)
                Assert.Equal(text, File.ReadAllText path)
            finally
                File.Delete path

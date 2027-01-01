namespace Samay.Brain.Tests

open NUnit.Framework
open System
open System.IO

[<TestFixture>]
type ConfigTests() =

    let configFilePath = "config.json"

    [<SetUp>]
    member _.Setup() =
        // Clean up config file and environment variables before each test
        if File.Exists(configFilePath) then
            File.Delete(configFilePath)
        Environment.SetEnvironmentVariable("DbFilePath", null)
        Environment.SetEnvironmentVariable("ChromaDbUrl", null)
        Environment.SetEnvironmentVariable("EmbeddingServiceUrl", null)
        Environment.SetEnvironmentVariable("LocalLlmUrl", null)
        Environment.SetEnvironmentVariable("GitLabApiUrl", null)

    [<Test>]
    member _.``Debug environment variables``() =
        Environment.SetEnvironmentVariable("SAMAY_DB_FILE_PATH", "debug_test.sqlite")
        let envValue = Environment.GetEnvironmentVariable("SAMAY_DB_FILE_PATH")
        printfn "Environment variable SAMAY_DB_FILE_PATH = %s" (if isNull envValue then "null" else envValue)
        Assert.That(envValue, Is.EqualTo("debug_test.sqlite"))

    [<Test>]
    member _.``Load default config when config file does not exist``() =
        let config = Samay.Brain.Config.Config.load()
        Assert.That(config.DbFilePath, Is.EqualTo("samay_brain.sqlite"))
        Assert.That(config.ChromaDbUrl, Is.EqualTo("http://localhost:8000"))
        Assert.That(config.EmbeddingServiceUrl, Is.EqualTo("http://localhost:8001/embed"))
        Assert.That(config.LocalLlmUrl, Is.EqualTo("http://localhost:8080/v1"))
        Assert.That(config.GitLabApiUrl, Is.EqualTo("https://gitlab.com/api/v4"))
        Assert.That(File.Exists(configFilePath), Is.True)

    [<Test>]
    member _.``Load config from file``() =
        let customConfig : Samay.Brain.Config.Config.AppConfig = {
            DbFilePath = "custom_test.sqlite"
            ChromaDbUrl = "http://localhost:9000"
            EmbeddingServiceUrl = "http://localhost:9001/embed"
            LocalLlmUrl = "http://localhost:9090/v1"
            LocalLlmApiKey = None
            GitLabApiUrl = "https://gitlab.example.com/api/v4"
            GitLabApiToken = "custom_token"
            DbConnectionString = "Data Source=custom_test.sqlite"
        }
        let json = System.Text.Json.JsonSerializer.Serialize(customConfig, System.Text.Json.JsonSerializerOptions(WriteIndented = true))
        File.WriteAllText(configFilePath, json)

        let config = Samay.Brain.Config.Config.load()
        Assert.That(config.DbFilePath, Is.EqualTo(customConfig.DbFilePath))
        Assert.That(config.ChromaDbUrl, Is.EqualTo(customConfig.ChromaDbUrl))
        Assert.That(config.EmbeddingServiceUrl, Is.EqualTo(customConfig.EmbeddingServiceUrl))
        Assert.That(config.LocalLlmUrl, Is.EqualTo(customConfig.LocalLlmUrl))
        Assert.That(config.GitLabApiUrl, Is.EqualTo(customConfig.GitLabApiUrl))

    [<Test>]
    member _.``Environment variables override config file values``() =
        // Set environment variables BEFORE creating the config file
        Environment.SetEnvironmentVariable("DbFilePath", "env_db.sqlite")
        Environment.SetEnvironmentVariable("ChromaDbUrl", "http://env-chroma:8000")
        Environment.SetEnvironmentVariable("EmbeddingServiceUrl", "http://env-embed:8001/embed")
        Environment.SetEnvironmentVariable("LocalLlmUrl", "http://env-llm:8080/v1")
        Environment.SetEnvironmentVariable("GitLabApiUrl", "https://env.gitlab.com/api/v4")

        // Debug: Check if environment variables are set
        printfn "Environment variable DbFilePath = %s" (if isNull (Environment.GetEnvironmentVariable("DbFilePath")) then "null" else Environment.GetEnvironmentVariable("DbFilePath"))

        let customConfig : Samay.Brain.Config.Config.AppConfig = {
            DbFilePath = "custom_test.sqlite"
            ChromaDbUrl = "http://localhost:9000"
            EmbeddingServiceUrl = "http://localhost:9001/embed"
            LocalLlmUrl = "http://localhost:9090/v1"
            LocalLlmApiKey = None
            GitLabApiUrl = "https://gitlab.example.com/api/v4"
            GitLabApiToken = "custom_token"
            DbConnectionString = "Data Source=custom_test.sqlite"
        }
        let json = System.Text.Json.JsonSerializer.Serialize(customConfig, System.Text.Json.JsonSerializerOptions(WriteIndented = true))
        File.WriteAllText(configFilePath, json)

        let config = Samay.Brain.Config.Config.load()
        
        // Debug: Check what the config actually loaded
        printfn "Config.DbFilePath = %s" config.DbFilePath
        printfn "Config.ChromaDbUrl = %s" config.ChromaDbUrl
        
        Assert.That(config.DbFilePath, Is.EqualTo("env_db.sqlite"))
        Assert.That(config.ChromaDbUrl, Is.EqualTo("http://env-chroma:8000"))
        Assert.That(config.EmbeddingServiceUrl, Is.EqualTo("http://env-embed:8001/embed"))
        Assert.That(config.LocalLlmUrl, Is.EqualTo("http://env-llm:8080/v1"))
        Assert.That(config.GitLabApiUrl, Is.EqualTo("https://env.gitlab.com/api/v4"))

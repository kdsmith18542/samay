namespace Samay.Brain

open System
open System.IO
open System.Text.Json
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Configuration.Json
open Microsoft.Extensions.Configuration.UserSecrets

module Config =
    [<CLIMutable>]
    type AppConfig = {
        DbFilePath: string
        ChromaDbUrl: string
        EmbeddingServiceUrl: string
        LocalLlmUrl: string
        LocalLlmApiKey: string option
        GitLabApiUrl: string
        GitLabApiToken: string
        DbConnectionString: string
    }

    let private configFilePath = "config.json"
    
    // Default configuration if the file doesn't exist
    let private defaultConfig = {
        DbFilePath = "samay_brain.sqlite"
        ChromaDbUrl = "http://localhost:8000"
        EmbeddingServiceUrl = "http://localhost:8001/embed"
        LocalLlmUrl = "http://localhost:8080/v1"
        LocalLlmApiKey = None
        GitLabApiUrl = "https://gitlab.com/api/v4"
        GitLabApiToken = ""
        DbConnectionString = "Data Source=samay_brain.sqlite"
    }

    /// Loads configuration from config.json, or creates a default one.
    /// Environment variables override config file values for sensitive data.
    let load () : AppConfig =
        let currentDir = Directory.GetCurrentDirectory()
        let absoluteConfigPath = Path.Combine(currentDir, configFilePath)
        
        let config = 
            ConfigurationBuilder()
                .AddJsonFile(absoluteConfigPath, optional = true, reloadOnChange = true)
                .AddUserSecrets<AppConfig>()
                .AddEnvironmentVariables()
                .Build()
        
        let dbFilePath = (config :> Microsoft.Extensions.Configuration.IConfiguration).GetValue<string>("DbFilePath", defaultConfig.DbFilePath)
        
        let localLlmApiKey = (config :> Microsoft.Extensions.Configuration.IConfiguration).GetValue<string>("LocalLlmApiKey")
        
        let appConfig = {
            DbFilePath = dbFilePath
            ChromaDbUrl = (config :> Microsoft.Extensions.Configuration.IConfiguration).GetValue<string>("ChromaDbUrl", defaultConfig.ChromaDbUrl)
            EmbeddingServiceUrl = (config :> Microsoft.Extensions.Configuration.IConfiguration).GetValue<string>("EmbeddingServiceUrl", defaultConfig.EmbeddingServiceUrl)
            LocalLlmUrl = (config :> Microsoft.Extensions.Configuration.IConfiguration).GetValue<string>("LocalLlmUrl", defaultConfig.LocalLlmUrl)
            LocalLlmApiKey = if isNull localLlmApiKey then None else Some localLlmApiKey
            GitLabApiUrl = (config :> Microsoft.Extensions.Configuration.IConfiguration).GetValue<string>("GitLabApiUrl", defaultConfig.GitLabApiUrl)
            GitLabApiToken = (config :> Microsoft.Extensions.Configuration.IConfiguration).GetValue<string>("GitLabApiToken", defaultConfig.GitLabApiToken)
            DbConnectionString = $"Data Source={dbFilePath}"
        }

        if not (File.Exists(absoluteConfigPath)) then
            let json = JsonSerializer.Serialize(appConfig, JsonSerializerOptions(WriteIndented = true))
            File.WriteAllText(absoluteConfigPath, json)

        appConfig

namespace Samay.Core

open System
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open System.Text.Json.Serialization

[<CLIMutable>]
type ProviderConfig = {
    Kind: string          // "openai-compatible" | "anthropic" | "mock"
    BaseUrl: string
    Model: string
    ApiKey: string option
    Temperature: float
    MaxTokens: int option
}

[<CLIMutable>]
type EmbeddingConfig = {
    Kind: string          // "http"
    BaseUrl: string
    Model: string
    ApiKey: string option
    Dimensions: int
}

[<CLIMutable>]
type AgentSettings = {
    MaxSteps: int
    MaxContextChars: int
    UseMemory: bool
}

[<CLIMutable>]
type ServerSettings = {
    BindAddress: string
    Port: int
    RequireAuth: bool
    ApiKeys: string list
    AllowedRoots: string list
    AllowWrite: bool
    AllowShell: bool
}

[<CLIMutable>]
type SamayConfig = {
    DataDir: string
    DbPath: string
    Offline: bool
    Provider: ProviderConfig
    Embeddings: EmbeddingConfig option
    Agent: AgentSettings
    Server: ServerSettings
}

/// Configuration loading and environment overrides.
module Config =

    let jsonOptions =
        let o = JsonSerializerOptions(JsonSerializerDefaults.Web)
        o.WriteIndented <- true
        o.Converters.Add(JsonFSharpConverter())
        o

    let defaultDataDir () =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".samay")

    let defaults () : SamayConfig =
        let dataDir = defaultDataDir ()
        {
            DataDir = dataDir
            DbPath = Path.Combine(dataDir, "samay.db")
            Offline = false
            Provider = {
                Kind = "openai-compatible"
                BaseUrl = "http://localhost:8080/v1"
                Model = "local-model"
                ApiKey = None
                Temperature = 0.2
                MaxTokens = Some 1024
            }
            Embeddings = None
            Agent = { MaxSteps = 8; MaxContextChars = 12000; UseMemory = true }
            Server = {
                BindAddress = "127.0.0.1"
                Port = 5000
                RequireAuth = false
                ApiKeys = []
                AllowedRoots = []
                AllowWrite = true
                AllowShell = false
            }
        }

    let rec private mergeNodes (baseNode: JsonNode) (overrideNode: JsonNode) : JsonNode =
        match baseNode, overrideNode with
        | (:? JsonObject as b), (:? JsonObject as o) ->
            let result = b.DeepClone().AsObject()
            for kv in o do
                let mutable existing : JsonNode = null
                let hasExisting = result.TryGetPropertyValue(kv.Key, &existing)
                if hasExisting && not (isNull existing) && not (isNull kv.Value) then
                    result.[kv.Key] <- mergeNodes existing kv.Value
                else
                    result.[kv.Key] <- (if isNull kv.Value then null else kv.Value.DeepClone())
            result :> JsonNode
        | _ -> overrideNode.DeepClone()

    let private envOr (name: string) (fallback: string) =
        match Environment.GetEnvironmentVariable(name) with
        | null | "" -> fallback
        | v -> v

    let private envOpt (name: string) =
        match Environment.GetEnvironmentVariable(name) with
        | null | "" -> None
        | v -> Some v

    let private envBool (name: string) (fallback: bool) =
        match Environment.GetEnvironmentVariable(name) with
        | null | "" -> fallback
        | v ->
            match Boolean.TryParse(v.Trim()) with
            | true, b -> b
            | _ -> fallback

    let private envInt (name: string) (fallback: int) =
        match Environment.GetEnvironmentVariable(name) with
        | null | "" -> fallback
        | v ->
            match Int32.TryParse(v.Trim()) with
            | true, i -> i
            | _ -> fallback

    let private envFloat (name: string) (fallback: float) =
        match Environment.GetEnvironmentVariable(name) with
        | null | "" -> fallback
        | v ->
            match Double.TryParse(v.Trim(), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture) with
            | true, f -> f
            | _ -> fallback

    let private splitList (s: string) =
        s.Split([| ','; ';' |], StringSplitOptions.RemoveEmptyEntries)
        |> Array.map (fun x -> x.Trim())
        |> Array.filter (fun x -> x <> "")
        |> List.ofArray

    /// True when the URL host is loopback (localhost / 127.x / ::1).
    let isLoopbackUrl (url: string) : bool =
        try
            let uri = Uri(url)
            if uri.IsLoopback then true
            else
                match uri.Host with
                | "localhost" | "127.0.0.1" | "::1" | "[::1]" -> true
                | h when h.StartsWith("127.") -> true
                | _ -> false
        with _ -> false

    let private applyEnv (cfg: SamayConfig) : SamayConfig =
        let provider =
            { cfg.Provider with
                Kind = envOr "SAMAY_PROVIDER_KIND" cfg.Provider.Kind
                BaseUrl = envOr "SAMAY_BASE_URL" cfg.Provider.BaseUrl
                Model = envOr "SAMAY_MODEL" cfg.Provider.Model
                ApiKey = (match envOpt "SAMAY_API_KEY" with | Some v -> Some v | None -> cfg.Provider.ApiKey)
                Temperature = envFloat "SAMAY_TEMPERATURE" cfg.Provider.Temperature
                MaxTokens =
                    match Environment.GetEnvironmentVariable("SAMAY_MAX_TOKENS") with
                    | null | "" -> cfg.Provider.MaxTokens
                    | v ->
                        match Int32.TryParse(v.Trim()) with
                        | true, i when i > 0 -> Some i
                        | _ -> cfg.Provider.MaxTokens }
        let embeddings =
            match envOpt "SAMAY_EMBEDDINGS_URL" with
            | Some url ->
                Some {
                    Kind = "http"
                    BaseUrl = url
                    Model = envOr "SAMAY_EMBEDDINGS_MODEL" "text-embedding-3-small"
                    ApiKey = envOpt "SAMAY_EMBEDDINGS_API_KEY"
                    Dimensions = envInt "SAMAY_EMBEDDINGS_DIMENSIONS" 384
                }
            | None -> cfg.Embeddings
        let server =
            { cfg.Server with
                BindAddress = envOr "SAMAY_BIND" cfg.Server.BindAddress
                Port = envInt "SAMAY_PORT" cfg.Server.Port
                RequireAuth = envBool "SAMAY_REQUIRE_AUTH" cfg.Server.RequireAuth
                ApiKeys =
                    match envOpt "SAMAY_API_KEYS" with
                    | Some v -> splitList v
                    | None -> cfg.Server.ApiKeys
                AllowedRoots =
                    match envOpt "SAMAY_ALLOWED_ROOTS" with
                    | Some v -> splitList v
                    | None -> cfg.Server.AllowedRoots
                AllowWrite = envBool "SAMAY_ALLOW_WRITE" cfg.Server.AllowWrite
                AllowShell = envBool "SAMAY_ALLOW_SHELL" cfg.Server.AllowShell }
        let agent =
            { cfg.Agent with
                MaxSteps = envInt "SAMAY_MAX_STEPS" cfg.Agent.MaxSteps
                MaxContextChars = envInt "SAMAY_MAX_CONTEXT_CHARS" cfg.Agent.MaxContextChars
                UseMemory = envBool "SAMAY_USE_MEMORY" cfg.Agent.UseMemory }
        let dataDir = envOr "SAMAY_DATA_DIR" cfg.DataDir
        let dbPath = envOr "SAMAY_DB_PATH" cfg.DbPath
        { cfg with
            DataDir = dataDir
            DbPath = dbPath
            Offline = envBool "SAMAY_OFFLINE" cfg.Offline
            Provider = provider
            Embeddings = embeddings
            Agent = agent
            Server = server }

    /// Load configuration from an optional JSON file, layered over defaults, then environment overrides.
    let load (configPath: string option) : SamayConfig =
        let mutable cfg = defaults ()
        let dataDirOverride = envOpt "SAMAY_DATA_DIR"
        match dataDirOverride with
        | Some dir ->
            cfg <- { cfg with DataDir = dir; DbPath = Path.Combine(dir, "samay.db") }
        | None -> ()
        let path =
            match configPath with
            | Some p -> p
            | None -> envOr "SAMAY_CONFIG" (Path.Combine(cfg.DataDir, "config.json"))
        if File.Exists(path) then
            try
                let fileJson = JsonNode.Parse(File.ReadAllText(path))
                let baseJson = JsonSerializer.SerializeToNode(cfg, jsonOptions)
                let merged = mergeNodes baseJson fileJson
                cfg <- JsonSerializer.Deserialize<SamayConfig>(merged.ToJsonString(), jsonOptions)
            with ex ->
                eprintfn "Warning: failed to parse config file %s: %s" path ex.Message
        applyEnv cfg

    /// Load configuration using defaults and environment only.
    let loadDefault () : SamayConfig = load None

    /// Write a config file (default config when omitted).
    let save (path: string) (cfg: SamayConfig) =
        let dir = Path.GetDirectoryName(Path.GetFullPath(path))
        if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory(dir) |> ignore
        File.WriteAllText(path, JsonSerializer.Serialize(cfg, jsonOptions))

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
    /// The longest answer in tokens. None leaves it to the model server.
    MaxTokens: int option
}

[<CLIMutable>]
type EmbeddingConfig = {
    Kind: string          // "http" | "local" | "hash"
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

/// What agent tools may do. Both permissions are opt-in.
[<CLIMutable>]
type ToolPolicy = {
    AllowWrite: bool
    AllowShell: bool
}

/// What is added to prompts automatically by the Claude Code hook and the OpenCode plugin.
[<CLIMutable>]
type RecallSettings = {
    Enabled: bool
    /// The most characters added to one prompt.
    MaxChars: int
}

[<CLIMutable>]
type SamayConfig = {
    DataDir: string
    DbPath: string
    Offline: bool
    Provider: ProviderConfig
    Embeddings: EmbeddingConfig option
    Agent: AgentSettings
    Tools: ToolPolicy
    Recall: RecallSettings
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
                MaxTokens = None
            }
            Embeddings = None
            Agent = { MaxSteps = 8; MaxContextChars = 12000; UseMemory = true }
            Tools = { AllowWrite = false; AllowShell = false }
            Recall = { Enabled = true; MaxChars = 1500 }
        }

    let rec private mergeNodes (baseNode: JsonNode) (overrideNode: JsonNode) : JsonNode =
        match baseNode, overrideNode with
        | (:? JsonObject as b), (:? JsonObject as o) ->
            let result = b.DeepClone().AsObject()
            for kv in o do
                let existingKey =
                    result
                    |> Seq.map (fun property -> property.Key)
                    |> Seq.tryFind (fun key -> String.Equals(key, kv.Key, StringComparison.OrdinalIgnoreCase))
                match existingKey with
                | Some key ->
                    let mutable existing : JsonNode = null
                    if result.TryGetPropertyValue(key, &existing) && not (isNull existing) && not (isNull kv.Value) then
                        result.[key] <- mergeNodes existing kv.Value
                    else
                        result.[key] <- (if isNull kv.Value then null else kv.Value.DeepClone())
                | None ->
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
            | true, f when Double.IsFinite f && f >= 0.0 -> f
            | _ -> fallback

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
            | None ->
                match envOpt "SAMAY_EMBEDDINGS_KIND" with
                | Some kind ->
                    let baseEmb =
                        cfg.Embeddings
                        |> Option.defaultValue {
                            Kind = "local"
                            BaseUrl = "http://localhost:8080/v1"
                            Model = "text-embedding-3-small"
                            ApiKey = None
                            Dimensions = 384
                        }
                    Some { baseEmb with Kind = kind.Trim().ToLowerInvariant() }
                | None -> cfg.Embeddings
        let tools =
            { AllowWrite = envBool "SAMAY_ALLOW_WRITE" cfg.Tools.AllowWrite
              AllowShell = envBool "SAMAY_ALLOW_SHELL" cfg.Tools.AllowShell }
        let agent =
            { cfg.Agent with
                MaxSteps = envInt "SAMAY_MAX_STEPS" cfg.Agent.MaxSteps
                MaxContextChars = envInt "SAMAY_MAX_CONTEXT_CHARS" cfg.Agent.MaxContextChars
                UseMemory = envBool "SAMAY_USE_MEMORY" cfg.Agent.UseMemory }
        let recall =
            { Enabled = envBool "SAMAY_RECALL" cfg.Recall.Enabled
              MaxChars = envInt "SAMAY_RECALL_MAX_CHARS" cfg.Recall.MaxChars }
        let dataDir = envOr "SAMAY_DATA_DIR" cfg.DataDir
        let dbPath = envOr "SAMAY_DB_PATH" cfg.DbPath
        { cfg with
            DataDir = dataDir
            DbPath = dbPath
            Offline = envBool "SAMAY_OFFLINE" cfg.Offline
            Provider = provider
            Embeddings = embeddings
            Agent = agent
            Tools = tools
            Recall = recall }

    let private hasApiKey (cfg: SamayConfig) =
        let isSet (key: string option) = key |> Option.exists (fun k -> not (String.IsNullOrWhiteSpace k))
        isSet cfg.Provider.ApiKey || (cfg.Embeddings |> Option.exists (fun e -> isSet e.ApiKey))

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
                match fileJson with
                | :? JsonObject as fileObj ->
                    let embeddingKey =
                        fileObj
                        |> Seq.map (fun kv -> kv.Key)
                        |> Seq.tryFind (fun key -> key.Equals("embeddings", StringComparison.OrdinalIgnoreCase))
                    match embeddingKey with
                    | Some key ->
                        match fileObj.[key] with
                        | :? JsonObject as embeddingObj ->
                            let defaults : EmbeddingConfig = {
                                Kind = "local"
                                BaseUrl = "http://localhost:8080/v1"
                                Model = "text-embedding-3-small"
                                ApiKey = None
                                Dimensions = 384
                            }
                            let defaultsNode = JsonSerializer.SerializeToNode(defaults, jsonOptions)
                            fileObj.[key] <- mergeNodes defaultsNode (embeddingObj.DeepClone())
                        | _ -> ()
                    | None -> ()
                | _ -> ()
                let baseJson = JsonSerializer.SerializeToNode(cfg, jsonOptions)
                let merged = mergeNodes baseJson fileJson
                cfg <- JsonSerializer.Deserialize<SamayConfig>(merged.ToJsonString(), jsonOptions)
                if hasApiKey cfg then PrivateFiles.restrict path
            with ex ->
                eprintfn "Warning: failed to parse config file %s: %s" path ex.Message
        applyEnv cfg

    /// Load configuration using defaults and environment only.
    let loadDefault () : SamayConfig = load None

    let private writeNew (path: string) (cfg: SamayConfig) =
        PrivateFiles.createDirectory (Path.GetDirectoryName(Path.GetFullPath path))
        use writer = new StreamWriter(PrivateFiles.create path)
        writer.Write(JsonSerializer.Serialize(cfg, jsonOptions))

    /// Write a config file, which only the current user can read on Linux and macOS.
    let save (path: string) (cfg: SamayConfig) =
        if File.Exists path then
            PrivateFiles.restrict path
            File.WriteAllText(path, JsonSerializer.Serialize(cfg, jsonOptions))
        else writeNew path cfg

    /// Write a config file only when none exists. Returns false and changes nothing when there is one.
    let trySaveNew (path: string) (cfg: SamayConfig) : bool =
        if File.Exists path then false
        else
            writeNew path cfg
            true

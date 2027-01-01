namespace Samay.Agent

open System
open System.Threading
open System.Threading.Tasks
open Samay.Core
open Samay.Memory
open Samay.Providers
open Samay.Tools

/// The composition root of the Samay agent. The toolkit entry point.
type SamayAgent(
    config: SamayConfig,
    llm: ILLMClient,
    memory: IMemoryStore,
    learning: ILearningStore,
    audit: IAuditLog,
    tools: ToolRegistry) =

    member _.Config = config
    member _.Llm = llm
    member _.Memory = memory
    member _.Learning = learning
    member _.Audit = audit
    member _.Tools = tools

    /// One-shot question/answer with memory retrieval.
    member this.AskAsync(projectId: string, prompt: string, ?workingDirectory: string, ?maxSteps: int, ?ct: CancellationToken) : Task<AgentRunResult> =
        let request = {
            ProjectId = projectId
            Prompt = prompt
            MaxSteps = defaultArg maxSteps config.Agent.MaxSteps
            UseMemory = config.Agent.UseMemory
            WorkingDirectory = workingDirectory
            AllowWrite = config.Tools.AllowWrite
            AllowShell = config.Tools.AllowShell
        }
        this.RunAsync(request, (fun _ -> ()), defaultArg ct CancellationToken.None)

    /// Run a fully specified agent request, streaming lifecycle steps to onStep.
    member _.RunAsync(request: AgentRequest, onStep: AgentStep -> unit, ct: CancellationToken) : Task<AgentRunResult> =
        let deps : AgentLoop.AgentLoopDeps = {
            Llm = llm
            Tools = tools
            Memory = Some memory
            Learning = Some learning
            Audit = Some audit
            Settings = config.Agent
            Temperature = config.Provider.Temperature
            MaxTokens = config.Provider.MaxTokens |> Option.filter (fun tokens -> tokens > 0)
        }
        AgentLoop.runAsync deps request onStep ct

    /// Combined project context (failed attempts, memory hits and matching workflows).
    member _.BuildContextAsync(projectId: string, query: string, ?limit: int, ?ct: CancellationToken) : Task<string> = task {
        let limit = defaultArg limit 5
        let ct = defaultArg ct CancellationToken.None
        let! hits = memory.SearchAsync({ Query = query; ProjectId = Some projectId; Kind = None; Limit = limit }, ct)
        let! workflows = learning.SearchWorkflowsAsync(query, Some projectId, limit, ct)
        let! failures = learning.SearchFailuresAsync(query, Some projectId, limit, ct)
        let! withSolutions = Formatting.resolveFailureWorkflowsAsync learning failures ct
        return Formatting.formatContextWithSolutions hits workflows withSolutions
    }

/// Factory functions for building a Samay agent from configuration or explicit components.
module SamayAgent =

    let createLlm (cfg: ProviderConfig) (offline: bool) : ILLMClient =
        let kind = cfg.Kind.Trim().ToLowerInvariant()
        match kind with
        | "mock" -> MockLlmClient(model = cfg.Model) :> ILLMClient
        | "anthropic" ->
            if offline then
                raise (InvalidOperationException("Offline mode forbids the Anthropic provider because it requires a non-local endpoint."))
            let key = cfg.ApiKey |> Option.defaultValue ""
            if String.IsNullOrWhiteSpace key then
                raise (InvalidOperationException("The Anthropic provider requires an API key (Provider.ApiKey or SAMAY_API_KEY)."))
            AnthropicClient(cfg.BaseUrl, cfg.Model, key) :> ILLMClient
        | "openai-compatible" | "openai" | "local" | "llamacpp" | "ollama" | "lmstudio" ->
            if cfg.BaseUrl.Contains(" ") then
                raise (InvalidOperationException("Provider BaseUrl is invalid."))
            if offline && not (Config.isLoopbackUrl cfg.BaseUrl) then
                raise (InvalidOperationException(sprintf "Offline mode forbids a non-local provider URL: %s" cfg.BaseUrl))
            OpenAiCompatibleClient(cfg.BaseUrl, cfg.Model, ?apiKey = cfg.ApiKey) :> ILLMClient
        | other ->
            raise (InvalidOperationException(sprintf "Unknown provider kind '%s'. Supported: openai-compatible, anthropic, mock." other))

    let createEmbedder (config: SamayConfig) : IEmbeddingClient =
        match config.Embeddings with
        | Some e ->
            let kind = if isNull e.Kind then "" else e.Kind.Trim().ToLowerInvariant()
            match kind with
            | "local" -> LocalEmbeddingClient() :> IEmbeddingClient
            | "hash" -> HashEmbedder() :> IEmbeddingClient
            | _ ->
                if config.Offline && not (Config.isLoopbackUrl e.BaseUrl) then
                    raise (InvalidOperationException(sprintf "Offline mode forbids a non-local embedding URL: %s" e.BaseUrl))
                HttpEmbeddingClient(e.BaseUrl, e.Model, e.Dimensions, ?apiKey = e.ApiKey) :> IEmbeddingClient
        | None -> LocalEmbeddingClient() :> IEmbeddingClient

    /// Create an agent using explicit components (useful for tests and custom wiring).
    let createWith (config: SamayConfig) (llm: ILLMClient) (memory: IMemoryStore) (learning: ILearningStore) (audit: IAuditLog) (tools: ToolRegistry) : SamayAgent =
        SamayAgent(config, llm, memory, learning, audit, tools)

    /// Create an agent entirely from configuration: SQLite store + configured provider + policy-gated tools.
    let create (config: SamayConfig) : SamayAgent =
        let llm = createLlm config.Provider config.Offline
        let embedder = createEmbedder config
        let store = SqliteMemoryStore(config.DbPath, embedder)
        let memory = store :> IMemoryStore
        let learning = store :> ILearningStore
        let audit = store :> IAuditLog
        memory.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
        let toolList =
            DefaultTools.forPolicy config.Tools.AllowWrite config.Tools.AllowShell
            @ MemoryTools.create memory learning
        let registry = ToolRegistry(toolList)
        SamayAgent(config, llm, memory, learning, audit, registry)

    /// Create a SQLite-backed store with the configured embedder (shared by the MCP server and CLI).
    let createStore (config: SamayConfig) : SqliteMemoryStore * IEmbeddingClient =
        let embedder = createEmbedder config
        let store = SqliteMemoryStore(config.DbPath, embedder)
        (store :> IMemoryStore).InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
        store, embedder

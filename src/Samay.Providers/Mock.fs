namespace Samay.Providers

open System
open System.Collections.Concurrent
open System.Threading.Tasks
open Samay.Core

module private MockDefaults =
    let respond (request: CompletionRequest) =
        let lastUser =
            request.Messages
            |> List.rev
            |> List.tryFind (fun m -> m.Role = "user")
            |> Option.map (fun m -> m.Content)
            |> Option.defaultValue ""
        let trimmed = if lastUser.Length > 200 then lastUser.Substring(0, 200) else lastUser
        sprintf "Mock response: %s" trimmed

/// Deterministic LLM client for tests, demos and fully offline smoke runs.
/// Responses are served from an optional script queue, then from a responder, then a default echo.
type MockLlmClient(?model: string, ?responder: (CompletionRequest -> string), ?script: string list) =
    let modelName = defaultArg model "mock"
    let queue = ConcurrentQueue<string>()
    do
        match script with
        | Some items -> for item in items do queue.Enqueue item
        | None -> ()

    /// Create a mock that always returns the same final answer.
    static member Final(text: string) = MockLlmClient(responder = (fun (_: CompletionRequest) -> text))

    /// Create a mock that plays back the given responses in order (last one repeats).
    static member Script(responses: string list) =
        let last = match List.tryLast responses with Some x -> x | None -> "Mock response."
        MockLlmClient(script = responses, responder = (fun (_: CompletionRequest) -> last))

    member _.Model = modelName

    interface ILLMClient with
        member _.Model = modelName
        member _.CompleteAsync(request, _ct) =
            let content =
                match queue.TryDequeue() with
                | true, value -> value
                | false, _ ->
                    match responder with
                    | Some r -> r request
                    | None -> MockDefaults.respond request
            Task.FromResult { Content = content; Model = modelName }

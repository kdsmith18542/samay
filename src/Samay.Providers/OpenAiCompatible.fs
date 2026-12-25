namespace Samay.Providers

open System
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading.Tasks
open Samay.Core

/// Raised when an LLM or embedding provider returns an error.
type ProviderException(message: string) =
    inherit Exception(message)

/// Client for OpenAI-compatible chat completion endpoints.
/// Works with llama.cpp server, Ollama, vLLM, LM Studio and hosted OpenAI APIs.
type OpenAiCompatibleClient(baseUrl: string, model: string, ?apiKey: string, ?httpClient: HttpClient, ?timeout: TimeSpan) =
    let http =
        match httpClient with
        | Some c -> c
        | None ->
            let c = new HttpClient()
            c.Timeout <- defaultArg timeout (TimeSpan.FromMinutes(5.0))
            c
    let endpoint = baseUrl.TrimEnd('/') + "/chat/completions"

    member _.Endpoint = endpoint

    interface ILLMClient with
        member _.Model = model
        member _.CompleteAsync(request: CompletionRequest, ct) = task {
            let body = JsonObject()
            body.["model"] <- JsonValue.Create(model)
            let msgs = JsonArray()
            for m in request.Messages do
                let o = JsonObject()
                o.["role"] <- JsonValue.Create(m.Role)
                o.["content"] <- JsonValue.Create(m.Content)
                msgs.Add o
            body.["messages"] <- msgs
            body.["temperature"] <- JsonValue.Create(request.Temperature)
            body.["stream"] <- JsonValue.Create(false)
            match request.MaxTokens with
            | Some mt -> body.["max_tokens"] <- JsonValue.Create(mt)
            | None -> ()
            use req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            req.Content <- new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            match apiKey with
            | Some k when not (String.IsNullOrWhiteSpace k) ->
                req.Headers.Authorization <- AuthenticationHeaderValue("Bearer", k)
            | _ -> ()
            let! resp = http.SendAsync(req, ct)
            let! text = resp.Content.ReadAsStringAsync(ct)
            if not resp.IsSuccessStatusCode then
                let snippet = if text.Length > 1000 then text.Substring(0, 1000) else text
                raise (ProviderException(sprintf "LLM endpoint %s returned HTTP %d: %s" endpoint (int resp.StatusCode) snippet))
            use doc = JsonDocument.Parse(text)
            let root = doc.RootElement
            let mutable content = ""
            match root.TryGetProperty("choices") with
            | true, choices when choices.ValueKind = JsonValueKind.Array && choices.GetArrayLength() > 0 ->
                let first = choices.[0]
                match first.TryGetProperty("message") with
                | true, msg ->
                    match msg.TryGetProperty("content") with
                    | true, c when c.ValueKind = JsonValueKind.String -> content <- c.GetString()
                    | true, c when c.ValueKind = JsonValueKind.Array ->
                        let sb = StringBuilder()
                        for part in c.EnumerateArray() do
                            match part.TryGetProperty("text") with
                            | true, t when t.ValueKind = JsonValueKind.String -> sb.Append(t.GetString()) |> ignore
                            | _ -> ()
                        content <- sb.ToString()
                    | _ -> ()
                | _ -> ()
            | _ -> ()
            let respModel =
                match root.TryGetProperty("model") with
                | true, m when m.ValueKind = JsonValueKind.String -> m.GetString()
                | _ -> model
            return { Content = content; Model = respModel }
        }

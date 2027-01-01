namespace Samay.Providers

open System
open System.Net.Http
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading.Tasks
open Samay.Core

/// Client for the Anthropic Messages API.
type AnthropicClient(baseUrl: string, model: string, apiKey: string, ?httpClient: HttpClient, ?timeout: TimeSpan, ?defaultMaxTokens: int) =
    let http =
        match httpClient with
        | Some c -> c
        | None ->
            let c = new HttpClient()
            c.Timeout <- defaultArg timeout (TimeSpan.FromMinutes(5.0))
            c
    let endpoint = baseUrl.TrimEnd('/') + "/messages"
    let defaultMaxTokens = defaultArg defaultMaxTokens 1024

    interface ILLMClient with
        member _.Model = model
        member _.CompleteAsync(request: CompletionRequest, ct) = task {
            let systemText =
                request.Messages
                |> List.filter (fun m -> m.Role = "system")
                |> List.map (fun m -> m.Content)
                |> String.concat "\n\n"
            let msgs = JsonArray()
            for m in request.Messages do
                if m.Role <> "system" then
                    let o = JsonObject()
                    o.["role"] <- JsonValue.Create(m.Role)
                    o.["content"] <- JsonValue.Create(m.Content)
                    msgs.Add o
            let body = JsonObject()
            body.["model"] <- JsonValue.Create(model)
            body.["max_tokens"] <- JsonValue.Create(request.MaxTokens |> Option.defaultValue defaultMaxTokens)
            body.["temperature"] <- JsonValue.Create(request.Temperature)
            body.["messages"] <- msgs
            if not (String.IsNullOrWhiteSpace systemText) then
                body.["system"] <- JsonValue.Create(systemText)
            use req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            req.Content <- new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            req.Headers.TryAddWithoutValidation("x-api-key", apiKey) |> ignore
            req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01") |> ignore
            let! resp = http.SendAsync(req, ct)
            let! text = resp.Content.ReadAsStringAsync(ct)
            if not resp.IsSuccessStatusCode then
                let snippet = if text.Length > 1000 then text.Substring(0, 1000) else text
                raise (ProviderException(sprintf "Anthropic endpoint %s returned HTTP %d: %s" endpoint (int resp.StatusCode) snippet))
            use doc = JsonDocument.Parse(text)
            let root = doc.RootElement
            let sb = StringBuilder()
            match root.TryGetProperty("content") with
            | true, blocks when blocks.ValueKind = JsonValueKind.Array ->
                for block in blocks.EnumerateArray() do
                    match block.TryGetProperty("type"), block.TryGetProperty("text") with
                    | (true, t), (true, txt) when t.GetString() = "text" && txt.ValueKind = JsonValueKind.String ->
                        sb.Append(txt.GetString()) |> ignore
                    | _ -> ()
            | _ -> ()
            let respModel =
                match root.TryGetProperty("model") with
                | true, m when m.ValueKind = JsonValueKind.String -> m.GetString()
                | _ -> model
            return { Content = sb.ToString(); Model = respModel }
        }

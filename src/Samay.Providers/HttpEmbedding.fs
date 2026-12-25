namespace Samay.Providers

open System
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading.Tasks
open Samay.Core

/// Client for OpenAI-compatible /embeddings endpoints (llama.cpp, Ollama, TEI, OpenAI, ...).
type HttpEmbeddingClient(baseUrl: string, model: string, dimensions: int, ?apiKey: string, ?httpClient: HttpClient, ?timeout: TimeSpan) =
    let http =
        match httpClient with
        | Some c -> c
        | None ->
            let c = new HttpClient()
            c.Timeout <- defaultArg timeout (TimeSpan.FromMinutes(2.0))
            c
    let endpoint = baseUrl.TrimEnd('/') + "/embeddings"
    let mutable dims = dimensions

    interface IEmbeddingClient with
        member _.Dimensions = dims
        member _.EmbedAsync(texts: string list, ct) = task {
            if texts.IsEmpty then return []
            else
                let body = JsonObject()
                body.["model"] <- JsonValue.Create(model)
                let inputs = JsonArray()
                for t in texts do inputs.Add(JsonValue.Create(t))
                body.["input"] <- inputs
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
                    raise (ProviderException(sprintf "Embedding endpoint %s returned HTTP %d: %s" endpoint (int resp.StatusCode) snippet))
                use doc = JsonDocument.Parse(text)
                let root = doc.RootElement
                let data = root.GetProperty("data")
                let items =
                    [ for item in data.EnumerateArray() do
                        let index =
                            match item.TryGetProperty("index") with
                            | true, i when i.ValueKind = JsonValueKind.Number -> i.GetInt32()
                            | _ -> 0
                        let vec =
                            item.GetProperty("embedding").EnumerateArray()
                            |> Seq.map (fun x -> x.GetSingle())
                            |> Array.ofSeq
                        index, vec ]
                    |> List.sortBy fst
                    |> List.map snd
                match items with
                | first :: _ when first.Length > 0 -> dims <- first.Length
                | _ -> ()
                return items
        }

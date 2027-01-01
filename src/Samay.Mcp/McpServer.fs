namespace Samay.Mcp

open System
open System.IO
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Samay.Core

/// MCP server speaking JSON-RPC 2.0 over newline-delimited stdio.
type McpServer(tools: McpTool list, ?serverName: string, ?serverVersion: string) =
    let byName = tools |> List.map (fun t -> t.Schema.Name, t) |> Map.ofList
    let serverName = defaultArg serverName "samay"
    let serverVersion = defaultArg serverVersion "0.1.0"
    static let supportedProtocols = set [ "2024-11-05"; "2025-03-26"; "2025-06-18" ]

    static member ToolSchemaJson (schema: ToolSchema) : JsonNode =
        let o = JsonObject()
        o.["name"] <- JsonValue.Create(schema.Name)
        o.["description"] <- JsonValue.Create(schema.Description)
        let props = JsonObject()
        let required = JsonArray()
        for param in schema.Parameters do
            let po = JsonObject()
            po.["type"] <- JsonValue.Create(param.Type)
            po.["description"] <- JsonValue.Create(param.Description)
            props.[param.Name] <- po
            if param.Required then required.Add(JsonValue.Create(param.Name))
        let inputSchema = JsonObject()
        inputSchema.["type"] <- JsonValue.Create("object")
        inputSchema.["properties"] <- props
        if required.Count > 0 then inputSchema.["required"] <- required
        o.["inputSchema"] <- inputSchema
        o :> JsonNode

    static member ArgumentsFromJson (node: JsonNode) : Map<string, string> =
        match node with
        | :? JsonObject as o ->
            o
            |> Seq.choose (fun kv ->
                match kv.Value with
                | null -> None
                | :? JsonValue as v ->
                    let mutable s = ""
                    if v.TryGetValue<string>(&s) then Some (kv.Key, s)
                    else Some (kv.Key, v.ToJsonString())
                | other -> Some (kv.Key, other.ToJsonString()))
            |> Map.ofSeq
        | _ -> Map.empty

    member private _.HandleAsync(methodName: string, id: JsonNode, paramsNode: JsonNode option, ct: CancellationToken) : Task<JsonNode> = task {
        match methodName with
        | "initialize" ->
            let requested =
                match paramsNode with
                | Some (:? JsonObject as p) -> JsonRpc.tryString (JsonRpc.tryProp p "protocolVersion")
                | _ -> None
            let protocol =
                match requested with
                | Some r when supportedProtocols.Contains r -> r
                | _ -> "2025-06-18"
            let result = JsonObject()
            result.["protocolVersion"] <- JsonValue.Create(protocol)
            let caps = JsonObject()
            caps.["tools"] <- JsonObject()
            result.["capabilities"] <- caps
            let info = JsonObject()
            info.["name"] <- JsonValue.Create(serverName)
            info.["version"] <- JsonValue.Create(serverVersion)
            result.["serverInfo"] <- info
            return JsonRpc.response id (result :> JsonNode)
        | "ping" -> return JsonRpc.response id (JsonObject() :> JsonNode)
        | "tools/list" ->
            let arr = JsonArray()
            for t in tools do
                arr.Add(McpServer.ToolSchemaJson t.Schema)
            let result = JsonObject()
            result.["tools"] <- arr
            return JsonRpc.response id (result :> JsonNode)
        | "tools/call" ->
            match paramsNode with
            | Some (:? JsonObject as p) ->
                let toolName = JsonRpc.tryString (JsonRpc.tryProp p "name") |> Option.defaultValue ""
                match Map.tryFind toolName byName with
                | None -> return JsonRpc.error id (-32602) (sprintf "Unknown tool: %s" toolName)
                | Some tool ->
                    let args = McpServer.ArgumentsFromJson (JsonRpc.tryProp p "arguments")
                    let! result = tool.Handler args ct
                    let content = JsonArray()
                    let textObj = JsonObject()
                    textObj.["type"] <- JsonValue.Create("text")
                    textObj.["text"] <- JsonValue.Create(result.Output)
                    content.Add textObj
                    let res = JsonObject()
                    res.["content"] <- content
                    res.["isError"] <- JsonValue.Create(result.IsError)
                    return JsonRpc.response id (res :> JsonNode)
            | _ -> return JsonRpc.error id (-32602) "tools/call requires params"
        | "resources/list" ->
            let result = JsonObject()
            result.["resources"] <- JsonArray()
            return JsonRpc.response id (result :> JsonNode)
        | "prompts/list" ->
            let result = JsonObject()
            result.["prompts"] <- JsonArray()
            return JsonRpc.response id (result :> JsonNode)
        | "shutdown" -> return JsonRpc.response id (JsonObject() :> JsonNode)
        | other -> return JsonRpc.error id (-32601) (sprintf "Method not found: %s" other)
    }

    /// Process newline-delimited JSON-RPC messages until EOF. Responses are written one per line.
    member this.RunAsync(input: TextReader, output: TextWriter, ct: CancellationToken) : Task<unit> =
        let rec loop () : Task<unit> = task {
            let! line = input.ReadLineAsync(ct).AsTask()
            if isNull line then
                return ()
            elif String.IsNullOrWhiteSpace line then
                return! loop ()
            else
                let parsed =
                    try Some (JsonNode.Parse(line))
                    with _ -> None
                match parsed with
                | None ->
                    do! output.WriteLineAsync((JsonRpc.error null (-32700) "Parse error").ToJsonString())
                    do! output.FlushAsync()
                    return! loop ()
                | Some (:? JsonObject as obj) ->
                    let hasId = obj.ContainsKey "id"
                    if not hasId then
                        // Notification (e.g. notifications/initialized): no response per JSON-RPC spec.
                        return! loop ()
                    else
                        let idNode = obj.["id"]
                        let methodName = JsonRpc.tryString (JsonRpc.tryProp obj "method") |> Option.defaultValue ""
                        let paramsNode = if obj.ContainsKey "params" then Some obj.["params"] else None
                        let! resp = this.HandleAsync(methodName, idNode, paramsNode, ct)
                        do! output.WriteLineAsync(resp.ToJsonString())
                        do! output.FlushAsync()
                        return! loop ()
                | Some _ ->
                    do! output.WriteLineAsync((JsonRpc.error null (-32600) "Invalid Request").ToJsonString())
                    do! output.FlushAsync()
                    return! loop ()
        }
        loop ()

    /// Convenience runner using Console stdin/stdout (stdout is reserved for the protocol).
    member this.RunStdioAsync(?ct: CancellationToken) : Task<unit> =
        this.RunAsync(Console.In, Console.Out, defaultArg ct CancellationToken.None)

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

    /// Run a tool. A failure becomes an error result, so one bad call doesn't end the session.
    static member private RunToolAsync (tool: McpTool, args: Result<Map<string, string>, string>, ct: CancellationToken) : Task<ToolResult> = task {
        match args with
        | Error message -> return { Output = sprintf "Invalid arguments: %s" message; IsError = true }
        | Ok args ->
            try
                return! tool.Handler args ct
            with ex when not ct.IsCancellationRequested ->
                return { Output = sprintf "%s failed: %s" tool.Schema.Name ex.Message; IsError = true }
    }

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
                    let args =
                        try Ok (McpServer.ArgumentsFromJson (JsonRpc.tryProp p "arguments"))
                        with ex -> Error ex.Message
                    let! result = McpServer.RunToolAsync(tool, args, ct)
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

    /// The reply to one line of input, or None for blank lines and notifications.
    member private this.ReplyAsync(line: string, ct: CancellationToken) : Task<string option> = task {
        if String.IsNullOrWhiteSpace line then return None
        else
            let parsed =
                try Ok (JsonNode.Parse line)
                with _ -> Error ()
            match parsed with
            | Error () -> return Some ((JsonRpc.error null (-32700) "Parse error").ToJsonString())
            | Ok (:? JsonObject as request) ->
                // Notifications (e.g. notifications/initialized) have no id and get no response.
                let mutable id : JsonNode = null
                try
                    if not (request.ContainsKey "id") then return None
                    else
                        id <- request.["id"]
                        let methodName = JsonRpc.tryString (JsonRpc.tryProp request "method") |> Option.defaultValue ""
                        let paramsNode = if request.ContainsKey "params" then Some request.["params"] else None
                        let! response = this.HandleAsync(methodName, id, paramsNode, ct)
                        return Some (response.ToJsonString())
                with ex when not ct.IsCancellationRequested ->
                    // Duplicate keys and broken Unicode escapes only surface when the message is read.
                    let message = sprintf "Invalid Request: %s" ex.Message
                    return
                        try Some ((JsonRpc.error id (-32600) message).ToJsonString())
                        with _ -> Some ((JsonRpc.error null (-32600) message).ToJsonString())
            | Ok _ -> return Some ((JsonRpc.error null (-32600) "Invalid Request").ToJsonString())
    }

    /// Process newline-delimited JSON-RPC messages until EOF. Responses are written one per line.
    member this.RunAsync(input: TextReader, output: TextWriter, ct: CancellationToken) : Task<unit> = task {
        // A loop, not recursion: reads from stdin complete synchronously, so recursion would use up the stack.
        let mutable reading = true
        while reading do
            let! line = input.ReadLineAsync(ct).AsTask()
            if isNull line then reading <- false
            else
                let! reply = this.ReplyAsync(line, ct)
                match reply with
                | Some text ->
                    do! output.WriteLineAsync(text)
                    do! output.FlushAsync()
                | None -> ()
    }

    /// Serve stdin and stdout, which are reserved for the protocol. MCP messages are UTF-8, whatever the console's encoding is.
    member this.RunStdioAsync(?ct: CancellationToken) : Task<unit> = task {
        let utf8 = Text.UTF8Encoding false
        use input = new StreamReader(Console.OpenStandardInput(), utf8)
        use output = new StreamWriter(Console.OpenStandardOutput(), utf8, NewLine = "\n")
        do! this.RunAsync(input, output, defaultArg ct CancellationToken.None)
    }

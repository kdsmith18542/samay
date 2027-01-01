namespace Samay.Mcp

open System.Text.Json.Nodes

/// Minimal JSON-RPC 2.0 helpers for the MCP stdio transport.
module JsonRpc =

    let response (id: JsonNode) (result: JsonNode) : JsonNode =
        let o = JsonObject()
        o.["jsonrpc"] <- JsonValue.Create("2.0")
        o.["id"] <- (if isNull id then null else id.DeepClone())
        o.["result"] <- (if isNull result then (JsonObject() :> JsonNode) else result)
        o :> JsonNode

    let error (id: JsonNode) (code: int) (message: string) : JsonNode =
        let e = JsonObject()
        e.["code"] <- JsonValue.Create(code)
        e.["message"] <- JsonValue.Create(message)
        let o = JsonObject()
        o.["jsonrpc"] <- JsonValue.Create("2.0")
        o.["id"] <- (if isNull id then null else id.DeepClone())
        o.["error"] <- e
        o :> JsonNode

    /// Read an optional string from a JSON value.
    let tryString (node: JsonNode) : string option =
        match node with
        | :? JsonValue as v ->
            let mutable s = ""
            if v.TryGetValue<string>(&s) then Some s else None
        | _ -> None

    /// Read an optional property from a JSON object without exceptions.
    let tryProp (o: JsonObject) (name: string) : JsonNode =
        let mutable node : JsonNode = null
        if o.TryGetPropertyValue(name, &node) then node else null

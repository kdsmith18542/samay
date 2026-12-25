namespace Samay.API

open System
open System.Text.Json
open System.Text.Json.Serialization
open Samay.Brain.Shared

/// Custom JSON converter for F# discriminated unions
type FSharpDiscriminatedUnionConverter<'T>() =
    inherit JsonConverter<'T>()
    
    override _.Read(reader: byref<Utf8JsonReader>, typeToConvert: Type, options: JsonSerializerOptions) =
        if reader.TokenType = JsonTokenType.String then
            let value = reader.GetString()
            match typeof<'T> with
            | t when t = typeof<ActionType> ->
                let actionType = 
                    match value with
                    | "displayMessage" -> ActionType.DisplayMessage
                    | "displayDiff" -> ActionType.DisplayDiff
                    | "renderIssueList" -> ActionType.RenderIssueList
                    | _ -> ActionType.DisplayMessage // Default fallback
                actionType :> obj :?> 'T
            | _ ->
                raise (JsonException($"Unsupported discriminated union type: {typeof<'T>.Name}"))
        else
            raise (JsonException($"Expected string for discriminated union, got {reader.TokenType}"))
    
    override _.Write(writer: Utf8JsonWriter, value: 'T, options: JsonSerializerOptions) =
        match typeof<'T> with
        | t when t = typeof<ActionType> ->
            let actionType = value :> obj :?> ActionType
            let stringValue = 
                match actionType with
                | ActionType.DisplayMessage -> "displayMessage"
                | ActionType.DisplayDiff -> "displayDiff"
                | ActionType.RenderIssueList -> "renderIssueList"
            writer.WriteStringValue(stringValue)
        | _ ->
            raise (JsonException($"Unsupported discriminated union type: {typeof<'T>.Name}"))

/// Custom JSON converter for Action type
type ActionConverter() =
    inherit JsonConverter<Action>()
    
    override _.Read(reader: byref<Utf8JsonReader>, typeToConvert: Type, options: JsonSerializerOptions) =
        if reader.TokenType <> JsonTokenType.StartObject then
            raise (JsonException("Expected object for Action"))
        
        let mutable actionType = ActionType.DisplayMessage
        let mutable payload = Unchecked.defaultof<obj>
        
        while reader.Read() && reader.TokenType <> JsonTokenType.EndObject do
            if reader.TokenType = JsonTokenType.PropertyName then
                let propertyName = reader.GetString()
                reader.Read() |> ignore
                
                match propertyName with
                | "actionType" ->
                    let actionTypeString = reader.GetString()
                    actionType <- 
                        match actionTypeString with
                        | "displayMessage" -> ActionType.DisplayMessage
                        | "displayDiff" -> ActionType.DisplayDiff
                        | "renderIssueList" -> ActionType.RenderIssueList
                        | _ -> ActionType.DisplayMessage
                | "payload" ->
                    payload <- JsonSerializer.Deserialize<obj>(&reader, options)
                | _ -> ()
        
        { ActionType = actionType; Payload = payload }
    
    override _.Write(writer: Utf8JsonWriter, value: Action, options: JsonSerializerOptions) =
        writer.WriteStartObject()
        
        writer.WritePropertyName("actionType")
        let actionTypeString = 
            match value.ActionType with
            | ActionType.DisplayMessage -> "displayMessage"
            | ActionType.DisplayDiff -> "displayDiff"
            | ActionType.RenderIssueList -> "renderIssueList"
        writer.WriteStringValue(actionTypeString)
        
        writer.WritePropertyName("payload")
        JsonSerializer.Serialize(writer, value.Payload, options)
        
        writer.WriteEndObject()

/// Custom JSON converter for JsonResult type
type JsonResultConverter() =
    inherit JsonConverter<JsonResult>()
    
    override _.Read(reader: byref<Utf8JsonReader>, typeToConvert: Type, options: JsonSerializerOptions) =
        if reader.TokenType <> JsonTokenType.StartObject then
            raise (JsonException("Expected object for JsonResult"))
        
        let mutable actions = []
        
        while reader.Read() && reader.TokenType <> JsonTokenType.EndObject do
            if reader.TokenType = JsonTokenType.PropertyName then
                let propertyName = reader.GetString()
                reader.Read() |> ignore
                
                match propertyName with
                | "actions" ->
                    actions <- JsonSerializer.Deserialize<Action list>(&reader, options)
                | _ -> ()
        
        { Actions = actions }
    
    override _.Write(writer: Utf8JsonWriter, value: JsonResult, options: JsonSerializerOptions) =
        writer.WriteStartObject()
        
        writer.WritePropertyName("actions")
        JsonSerializer.Serialize(writer, value.Actions, options)
        
        writer.WriteEndObject() 
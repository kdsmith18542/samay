namespace Samay.Core

open System.Threading.Tasks

/// Registry of tools available to an agent. Order of tools is preserved for prompts.
type ToolRegistry(tools: ITool list) =
    let byName = tools |> List.map (fun t -> t.Schema.Name, t) |> Map.ofList

    static member Empty = ToolRegistry([])

    member _.Schemas : ToolSchema list = tools |> List.map (fun t -> t.Schema)

    member _.Names : string list = tools |> List.map (fun t -> t.Schema.Name)

    member _.TryFind(name: string) : ITool option = Map.tryFind name byName

    member _.WithTools(more: ITool list) = ToolRegistry(tools @ more)

    /// Execute a tool by name. Unknown tools and thrown exceptions become error results, never crashes.
    member _.InvokeAsync(name: string, args: Map<string, string>, context: ToolContext) : Task<ToolResult> = task {
        match Map.tryFind name byName with
        | None ->
            return { Output = sprintf "Unknown tool: %s. Available tools: %s" name (tools |> List.map (fun t -> t.Schema.Name) |> String.concat ", "); IsError = true }
        | Some tool ->
            try
                return! tool.ExecuteAsync(args, context)
            with ex ->
                return { Output = sprintf "Tool '%s' failed: %s" name ex.Message; IsError = true }
    }

namespace Samay.Brain

open System
open System.Text.Json
open Samay.Brain.Types
open Samay.Brain.Shared
open Commands
open Samay.Brain.ToolRegistry
open Samay.Brain.LLMProvider
open Samay.Brain.Config

/// Response from the router LLM
[<CLIMutable>]
type RouterResponse = {
    Tool: string
    Arguments: Map<string, string>
}

/// Advanced agentic chat handler
module AgenticChatHandler =
    
    /// Step 1: Dynamic Prompt Generation & Intent Recognition
    let private generateRouterPrompt (userMessage: string) (availableTools: ToolDefinition list) : string =
        let toolsDescription = generateToolsPrompt availableTools
        
        $"""You are an intelligent routing agent. Your job is to analyze the user's request and determine which tool should be used. Respond ONLY with a JSON object.

The available tools are:
{toolsDescription}

Based on the user's request, select the most appropriate tool and extract its arguments. If a required argument is missing, set its value to null.

User Request: {userMessage}

Respond with JSON in this exact format:
{{
  "tool": "tool_name",
  "arguments": {{
    "arg1": "value1",
    "arg2": "value2"
  }}
}}"""
    
    /// Step 2: Parse router response
    let private parseRouterResponse (response: string) : Result<RouterResponse, string> =
        try
            let options = JsonSerializerOptions()
            options.PropertyNameCaseInsensitive <- true
            let routerResponse = JsonSerializer.Deserialize<RouterResponse>(response, options)
            Ok routerResponse
        with
        | ex -> Error $"Failed to parse router response: {ex.Message}"
    
    /// Step 3: Validate arguments and handle missing ones
    let private validateAndHandleMissingArgs (tool: ToolDefinition) (args: Map<string, string>) (userMessage: string) : Result<Map<string, string>, string> =
        match validateToolArguments tool args with
        | Ok validatedArgs -> Ok validatedArgs
        | Error missingArgs ->
            // Generate follow-up question for missing arguments
            let missingArgNames = 
                tool.Arguments 
                |> List.filter (fun arg -> arg.IsRequired && not (args.ContainsKey(arg.Name)))
                |> List.map (fun arg -> arg.Name)
            
            let followUpQuestion = 
                match missingArgNames with
                | [argName] -> 
                    let argDesc = tool.Arguments |> List.find (fun a -> a.Name = argName) |> fun a -> a.Description
                    $"I can help with that, but I need to know the {argName}. {argDesc}"
                | _ -> 
                    let joined = String.concat ", " missingArgNames
                    $"I can help with that, but I need more information: {joined}"
            
            Error followUpQuestion
    
    /// Step 4: Execute tool
    let private executeTool (tool: ToolDefinition) (args: Map<string, string>) (config: AppConfig) : Async<JsonResult> =
        tool.Execute config args
    
    /// Step 5: Stateful Response Synthesis
    let private generateResponseSynthesisPrompt (toolName: string) (args: Map<string, string>) (executionResult: JsonResult) : string =
        let argsStr = 
            args 
            |> Map.toList 
            |> List.map (fun (k, v) -> $"\"{k}\": \"{v}\"")
            |> String.concat ", "
        
        let resultStr = 
            executionResult.Actions
            |> List.map (fun action ->
                match action with
                | DisplayMessage payload -> $"Message: {payload.Message}"
                | DisplayDiff payload -> $"Diff for {payload.FilePath}"
                | RenderIssueList payload -> "Issue list rendered"
            )
            |> String.concat "; "
        
        $"""You are a helpful AI assistant. You have just completed a task for the user. Formulate a natural language response to inform them of the outcome.

Tool Used: {toolName}
Tool Arguments: {{{argsStr}}}
Tool Execution Result: {resultStr}

Provide a helpful, conversational response that explains what was accomplished and any relevant details from the result."""
    
    /// Main agentic chat handler
    let handleAgenticChat (config: AppConfig) (userMessage: string) (logger: ILogger) : Async<JsonResult> =
        async {
            try
                logger.LogInformation($"Starting agentic chat processing for: {userMessage}")
                
                // Get available tools
                let availableTools = getAvailableTools()
                logger.LogInformation($"Loaded {availableTools.Length} available tools")
                
                // Step 1: Generate router prompt
                let routerPrompt = generateRouterPrompt userMessage availableTools
                logger.LogInformation("Generated router prompt")
                
                // Call router LLM
                let llmConfig = getLLMConfig config
                let llmProvider = createProvider llmConfig
                let! routerResult = llmProvider.GetCompletionAsync("You are a routing agent.", routerPrompt)
                
                match routerResult with
                | Error error ->
                    logger.LogError($"Router LLM failed: {error}")
                    return { Actions = [DisplayMessage { Message = $"Sorry, I encountered an error while processing your request: {error}"; Level = "error" }] }
                
                | Ok routerResponse ->
                    logger.LogInformation($"Router response: {routerResponse}")
                    
                    // Step 2: Parse router response
                    match parseRouterResponse routerResponse with
                    | Error parseError ->
                        logger.LogError($"Failed to parse router response: {parseError}")
                        return { Actions = [DisplayMessage { Message = "I'm having trouble understanding how to help with that request. Could you try rephrasing it?"; Level = "error" }] }
                    
                    | Ok parsedResponse ->
                        logger.LogInformation($"Parsed tool: {parsedResponse.Tool}")
                        
                        // Find the selected tool
                        match findTool parsedResponse.Tool availableTools with
                        | None ->
                            logger.LogError($"Tool not found: {parsedResponse.Tool}")
                            return { Actions = [DisplayMessage { Message = $"I don't have a tool called '{parsedResponse.Tool}'. Could you try a different approach?"; Level = "error" }] }
                        
                        | Some tool ->
                            logger.LogInformation($"Found tool: {tool.Name}")
                            
                            // Step 3: Validate arguments
                            match validateAndHandleMissingArgs tool parsedResponse.Arguments userMessage with
                            | Error missingArgsMessage ->
                                logger.LogInformation($"Missing arguments, asking for clarification: {missingArgsMessage}")
                                return { Actions = [DisplayMessage { Message = missingArgsMessage; Level = "info" }] }
                            
                            | Ok validatedArgs ->
                                logger.LogInformation($"Arguments validated, executing tool: {tool.Name}")
                                
                                // Step 4: Execute tool
                                let! executionResult = executeTool tool validatedArgs config
                                logger.LogInformation($"Tool execution completed")
                                
                                // Step 5: Generate response synthesis
                                let synthesisPrompt = generateResponseSynthesisPrompt tool.Name validatedArgs executionResult
                                let! synthesisResult = llmProvider.GetCompletionAsync("You are a helpful AI assistant.", synthesisPrompt)
                                
                                match synthesisResult with
                                | Error synthesisError ->
                                    logger.LogError($"Response synthesis failed: {synthesisError}")
                                    // Fall back to the original execution result
                                    return executionResult
                                
                                | Ok synthesizedResponse ->
                                    logger.LogInformation("Response synthesis completed")
                                    return { Actions = [DisplayMessage { Message = synthesizedResponse; Level = "info" }] }
                
            with
            | ex ->
                logger.LogError($"Unexpected error in agentic chat: {ex.Message}")
                return { Actions = [DisplayMessage { Message = $"Sorry, I encountered an unexpected error: {ex.Message}"; Level = "error" }] }
        }
    
    /// Handle chat with fallback to simple mode
    let handleChat (config: AppConfig) (userMessage: string) (logger: ILogger) : Async<JsonResult> =
        async {
            // Check if this is a simple chat message or if we should use agentic mode
            let isSimpleChat = 
                userMessage.ToLower().Contains("hello") ||
                userMessage.ToLower().Contains("hi") ||
                userMessage.ToLower().Contains("help") ||
                userMessage.ToLower().Contains("what can you do") ||
                userMessage.ToLower().Contains("thanks") ||
                userMessage.ToLower().Contains("thank you")
            
            if isSimpleChat then
                // Use simple chat mode
                let llmConfig = getLLMConfig config
                let llmProvider = createProvider llmConfig
                let systemPrompt = "You are Samay, an AI development assistant. Be helpful, concise, and provide actionable advice."
                let! result = llmProvider.GetCompletionAsync(systemPrompt, userMessage)
                
                match result with
                | Ok response ->
                    return { Actions = [DisplayMessage { Message = response; Level = "info" }] }
                | Error error ->
                    return { Actions = [DisplayMessage { Message = $"Sorry, I encountered an error: {error}"; Level = "error" }] }
            else
                // Use agentic mode
                return! handleAgenticChat config userMessage logger
        } 
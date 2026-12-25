module Samay.Brain.AgenticChatHandler

open System
open System.Text.Json

open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.LLMProvider
open Samay.Brain.ToolRegistry
open Samay.Brain.Shared

/// Context for tool execution with enhanced state management
type ToolExecutionContext = {
    ToolName: string
    Arguments: Map<string, string>
    PreviousResults: JsonResult list
    UserContext: Map<string, string>
    SessionId: string
}

/// Enhanced router response with next steps
type EnhancedRouterResponse = {
    Tool: string
    Arguments: Map<string, string>
    NextSteps: string list option
}

/// Generate session ID for context tracking
let private generateSessionId () : string =
    Guid.NewGuid().ToString("N").[..7]

/// Clean LLM response by removing common artifacts
let private cleanLLMResponse (response: string) : string =
    response
        .Replace("```", "")
        .Replace("**", "")
        .Replace("<think>", "")
        .Replace("</think>", "")
        .Replace("<think>", "")
        .Replace("</think>", "")
        .Trim()

/// Step 1: Enhanced Router Prompt Generation with Context Awareness
let private generateRouterPrompt (userMessage: string) (availableTools: ToolRegistry.ToolDefinition list) (context: ToolExecutionContext option) : string =
    let toolsDescription = 
        availableTools
        |> List.map (fun tool ->
            let argsDesc = 
                tool.Arguments 
                |> List.map (fun arg -> $"  - {arg.Name} ({arg.Type}): {arg.Description}")
                |> String.concat "\n"
            $"**{tool.Name}**\n{tool.Description}\nArguments:\n{argsDesc}"
        )
        |> String.concat "\n\n"
    
    let contextInfo = 
        match context with
        | Some ctx when not ctx.PreviousResults.IsEmpty ->
            let previousTools = 
                ctx.PreviousResults
                |> List.map (fun result -> 
                    result.Actions
                    |> List.map (fun action ->
                        match action.ActionType with
                        | ActionType.DisplayMessage -> 
                            let payload = unbox<DisplayMessagePayload> action.Payload
                            $"Message: {payload.Message}"
                        | ActionType.DisplayDiff -> 
                            let payload = unbox<DisplayDiffPayload> action.Payload
                            $"Modified: {payload.FilePath}"
                        | ActionType.RenderIssueList -> "Analyzed issues"
                    )
                    |> String.concat "; "
                )
                |> String.concat " | "
            $"\n\nPrevious workflow context: {previousTools}"
        | _ -> ""
    
    $"""You are an intelligent routing agent. Analyze the user's request and determine the best tool to use.

Available Tools:
{toolsDescription}

User Request: "{userMessage}"{contextInfo}

Respond with a JSON object in this exact format:
{{
    "tool": "tool_name",
    "arguments": {{"arg1": "value1", "arg2": "value2"}},
    "next_steps": ["optional", "suggested", "next", "steps"]
}}

If no tool is appropriate, respond with: {{"tool": "none"}}

Important:
- Only use tools that are listed above
- Extract specific values from the user's request for arguments
- If arguments are missing, still suggest the tool but leave those arguments empty
- Be precise with tool names (case-sensitive)
- Consider the workflow context when suggesting next steps"""

/// Step 2: Enhanced Router Response Parsing
let private parseRouterResponse (response: string) : Result<EnhancedRouterResponse, string> =
    try
        let jsonDoc = JsonDocument.Parse(response.Trim())
        let root = jsonDoc.RootElement
        
        let tool = 
            let mutable toolElement = Unchecked.defaultof<JsonElement>
            if root.TryGetProperty("tool", &toolElement) then
                toolElement.GetString()
            else
                "none"
        
        let arguments = 
            let mutable argsElement = Unchecked.defaultof<JsonElement>
            if root.TryGetProperty("arguments", &argsElement) then
                let mutable args = Map.empty
                for prop in argsElement.EnumerateObject() do
                    args <- args.Add(prop.Name, prop.Value.GetString())
                args
            else
                Map.empty
        
        let nextSteps = 
            let mutable stepsElement = Unchecked.defaultof<JsonElement>
            if root.TryGetProperty("next_steps", &stepsElement) then
                if stepsElement.ValueKind = JsonValueKind.Array then
                    let steps = 
                        stepsElement.EnumerateArray()
                        |> Seq.map (fun elem -> elem.GetString())
                        |> List.ofSeq
                    Some steps
                else
                    None
            else
                None
        
        Ok { Tool = tool; Arguments = arguments; NextSteps = nextSteps }
    with
    | ex -> Error $"Failed to parse router response: {ex.Message}"

/// Step 3: Enhanced Argument Validation with Context-Aware Missing Argument Handling
let private validateAndHandleMissingArgs (tool: ToolRegistry.ToolDefinition) (providedArgs: Map<string, string>) (userMessage: string) (context: ToolExecutionContext option) : Result<Map<string, string>, string> =
    let requiredArgs = tool.Arguments |> List.filter (fun arg -> arg.IsRequired)
    let missingArgs = requiredArgs |> List.filter (fun arg -> not (providedArgs.ContainsKey(arg.Name)))
    
    if missingArgs.IsEmpty then
        Ok providedArgs
    else
        let missingArgNames = missingArgs |> List.map (fun arg -> arg.Name)
        
        let contextHint = 
            match context with
            | Some ctx when not ctx.PreviousResults.IsEmpty ->
                let lastResult = ctx.PreviousResults.Head
                let lastAction = lastResult.Actions.Head
                match lastAction.ActionType with
                | ActionType.DisplayMessage -> 
                    let payload = unbox<DisplayMessagePayload> lastAction.Payload
                    $" Based on the previous result: {payload.Message}"
                | ActionType.DisplayDiff -> 
                    let payload = unbox<DisplayDiffPayload> lastAction.Payload
                    $" Based on the file we just modified: {payload.FilePath}"
                | ActionType.RenderIssueList -> " Based on the issues we just analyzed"
            | _ -> ""
        
        let followUpQuestion = 
            match missingArgNames with
            | [argName] -> 
                let argDesc = tool.Arguments |> List.find (fun a -> a.Name = argName) |> fun a -> a.Description
                let argType = tool.Arguments |> List.find (fun a -> a.Name = argName) |> fun a -> a.Type
                
                let typeHint = 
                    match argType with
                    | "file_path" -> " Please provide a file path"
                    | "directory_path" -> " Please provide a directory path"
                    | "int" -> " Please provide a number"
                    | _ -> ""
                
                $"I can help with that, but I need to know the {argName}.{typeHint} {argDesc}{contextHint}"
            | _ -> 
                let joined = String.concat ", " missingArgNames
                let typeHints = 
                    missingArgNames
                    |> List.map (fun name ->
                        let argType = tool.Arguments |> List.find (fun a -> a.Name = name) |> fun a -> a.Type
                        match argType with
                        | "file_path" -> $"{name} (file path)"
                        | "directory_path" -> $"{name} (directory path)"
                        | "int" -> $"{name} (number)"
                        | _ -> name
                    )
                    |> String.concat ", "
                $"I can help with that, but I need more information: {typeHints}{contextHint}"
        
        Error followUpQuestion

/// Step 4: Execute tool with enhanced error handling
let private executeTool (tool: ToolRegistry.ToolDefinition) (args: Map<string, string>) (config: AppConfig) (context: ToolExecutionContext option) : Async<JsonResult> =
    async {
        try
            let! result = tool.Execute config args
            
            // Add context information to the result
            let enhancedActions = 
                match context with
                | Some ctx when not ctx.PreviousResults.IsEmpty ->
                    // Add context awareness to the result
                    let contextAction = { 
                        ActionType = ActionType.DisplayMessage; 
                        Payload = box { Message = $"Executed {tool.Name} as part of a multi-step workflow. Previous step: {ctx.ToolName}"; Level = "info" } 
                    }
                    contextAction :: result.Actions
                | _ -> result.Actions
            
            return { Actions = enhancedActions }
        with
        | ex -> 
            return { 
                Actions = [
                    { 
                        ActionType = ActionType.DisplayMessage; 
                        Payload = box { Message = $"Error executing {tool.Name}: {ex.Message}"; Level = "error" } 
                    }
                ] 
            }
    }

/// Step 5: Enhanced Stateful Response Synthesis with Tool Context Awareness
let private generateResponseSynthesisPrompt (toolName: string) (args: Map<string, string>) (executionResult: JsonResult) (context: ToolExecutionContext option) (nextSteps: string list option) : string =
    let argsStr = 
        args 
        |> Map.toList 
        |> List.map (fun (k, v) -> $"\"{k}\": \"{v}\"")
        |> String.concat ", "
    
    let resultStr = 
        executionResult.Actions
        |> List.map (fun action ->
            match action.ActionType with
            | ActionType.DisplayMessage -> 
                let payload = unbox<DisplayMessagePayload> action.Payload
                $"Message: {payload.Message}"
            | ActionType.DisplayDiff -> 
                let payload = unbox<DisplayDiffPayload> action.Payload
                $"Diff for {payload.FilePath}"
            | ActionType.RenderIssueList -> "Issue list rendered"
        )
        |> String.concat "; "
    
    let contextInfo = 
        match context with
        | Some ctx when not ctx.PreviousResults.IsEmpty ->
            let previousResults = 
                ctx.PreviousResults
                |> List.map (fun result ->
                    result.Actions
                    |> List.map (fun action ->
                        match action.ActionType with
                        | ActionType.DisplayMessage -> 
                            let payload = unbox<DisplayMessagePayload> action.Payload
                            payload.Message
                        | ActionType.DisplayDiff -> 
                            let payload = unbox<DisplayDiffPayload> action.Payload
                            $"Modified {payload.FilePath}"
                        | ActionType.RenderIssueList -> "Analyzed issues"
                    )
                    |> String.concat "; "
                )
                |> String.concat " | "
            $"\n\nThis was part of a workflow that previously executed: {previousResults}"
        | _ -> ""
    
    let nextStepsInfo = 
        match nextSteps with
        | Some steps when not steps.IsEmpty ->
            "\n\nNext suggested steps: " + (String.concat ", " steps)
        | _ -> ""
    
    "You are a helpful AI assistant with context awareness. You have just completed a task for the user. Formulate a natural language response that explains what was accomplished and provides helpful context.\n\n" +
    $"Tool Used: {toolName}\n" +
    $"Tool Arguments: {{{argsStr}}}\n" +
    $"Tool Execution Result: {resultStr}{contextInfo}{nextStepsInfo}\n\n" +
    "Provide a helpful, conversational response that:\n" +
    "1. Explains what was accomplished\n" +
    "2. Mentions any relevant details from the result\n" +
    "3. Acknowledges the workflow context if this was part of a multi-step process\n" +
    "4. Suggests next steps if applicable\n" +
    "5. Asks if the user needs anything else related to this task"

/// Step 6: Tool Chaining Support
let private shouldContinueWorkflow (nextSteps: string list option) (executionResult: JsonResult) : bool =
    match nextSteps with
    | Some steps when not steps.IsEmpty ->
        // Check if the execution was successful and next steps are available
        not (executionResult.Actions |> List.exists (fun action ->
            match action.ActionType with
            | ActionType.DisplayMessage -> 
                let payload = unbox<DisplayMessagePayload> action.Payload
                payload.Level = "error"
            | _ -> false
        ))
    | _ -> false

/// Main enhanced agentic chat handler with tool chaining support
let handleAgenticChat (config: AppConfig) (userMessage: string) (logger: ILogger) (sessionId: string option) : Async<JsonResult> =
    async {
        try
            logger.LogInformation($"Starting enhanced agentic chat processing for: {userMessage}")
            
            let sessionId = sessionId |> Option.defaultWith generateSessionId
            let mutable context = 
                { 
                    ToolName = ""; 
                    Arguments = Map.empty; 
                    PreviousResults = []; 
                    UserContext = Map.empty; 
                    SessionId = sessionId 
                }
            
            // Get available tools
            let availableTools = ToolRegistry.getAvailableTools()
            logger.LogInformation($"Loaded {availableTools.Length} available tools")
            
            // Step 1: Generate enhanced router prompt
            let routerPrompt = generateRouterPrompt userMessage availableTools (Some context)
            logger.LogInformation("Generated enhanced router prompt")
            
            // Call router LLM
            let llmConfig = getLLMConfig config
            let llmProvider = LLMProvider.createProvider llmConfig
            let! routerResult = llmProvider.GetCompletionAsync("You are an intelligent routing agent.", routerPrompt)
            
            match routerResult with
            | Error error ->
                logger.LogError($"Router LLM failed: {error}")
                return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Sorry, I encountered an error while processing your request: {error}"; Level = "error" } }] }
            
            | Ok routerResponse ->
                logger.LogInformation($"Router response: {routerResponse}")
                
                // Step 2: Parse enhanced router response
                match parseRouterResponse routerResponse with
                | Error parseError ->
                    logger.LogError($"Failed to parse router response: {parseError}")
                    return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = "I'm having trouble understanding how to help with that request. Could you try rephrasing it?"; Level = "error" } }] }
                
                | Ok parsedResponse ->
                    // Handle conversational responses
                    if parsedResponse.Tool.ToLower() = "none" then
                        let! conversationResult = (llmProvider : ILLMProvider).GetCompletionAsync(
                            "You are Samay, an AI development assistant. Be helpful, concise, and provide actionable advice.",
                            userMessage
                        )
                        match conversationResult with
                        | Ok response ->
                            let cleanedResponse = cleanLLMResponse response
                            return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = cleanedResponse; Level = "info" } }] }
                        | Error error ->
                            return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Sorry, I encountered an error: {error}"; Level = "error" } }] }
                    else
                        logger.LogInformation($"Parsed tool: {parsedResponse.Tool}")
                        
                        // Find the selected tool
                        match ToolRegistry.findTool parsedResponse.Tool availableTools with
                        | None ->
                            logger.LogError($"Tool not found: {parsedResponse.Tool}")
                            return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = $"I don't have a tool called '{parsedResponse.Tool}'. Could you try a different approach?"; Level = "error" } }] }
                        
                        | Some tool ->
                            logger.LogInformation($"Found tool: {tool.Name}")
                            
                            // Update context
                            context <- { context with ToolName = tool.Name; Arguments = parsedResponse.Arguments }
                            
                            // Step 3: Enhanced argument validation
                            match validateAndHandleMissingArgs tool parsedResponse.Arguments userMessage (Some context) with
                            | Error missingArgsMessage ->
                                logger.LogInformation($"Missing arguments, asking for clarification: {missingArgsMessage}")
                                return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = missingArgsMessage; Level = "info" } }] }
                            
                            | Ok validatedArgs ->
                                logger.LogInformation($"Arguments validated, executing tool: {tool.Name}")
                                
                                // Step 4: Execute tool
                                let! executionResult = executeTool tool validatedArgs config (Some context)
                                logger.LogInformation($"Tool execution completed")
                                
                                // Update context with result
                                context <- { context with PreviousResults = executionResult :: context.PreviousResults }
                                
                                // Step 5: Enhanced response synthesis
                                let synthesisPrompt = generateResponseSynthesisPrompt tool.Name validatedArgs executionResult (Some context) parsedResponse.NextSteps
                                let! synthesisResult = (llmProvider : ILLMProvider).GetCompletionAsync("You are a helpful AI assistant.", synthesisPrompt)
                                
                                match synthesisResult with
                                | Error synthesisError ->
                                    logger.LogError($"Response synthesis failed: {synthesisError}")
                                    // Fall back to the original execution result
                                    return executionResult
                                
                                | Ok synthesizedResponse ->
                                    logger.LogInformation("Enhanced response synthesis completed")
                                    
                                    // Check if we should continue with tool chaining
                                    if shouldContinueWorkflow parsedResponse.NextSteps executionResult then
                                        let nextStepsMsg = 
                                            match parsedResponse.NextSteps with
                                            | Some steps -> " Next steps available: " + (String.concat ", " steps)
                                            | None -> ""
                                        return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = synthesizedResponse + nextStepsMsg; Level = "info" } }] }
                                    else
                                        return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = synthesizedResponse; Level = "info" } }] }
            
        with
        | ex ->
            logger.LogError($"Unexpected error in enhanced agentic chat: {ex.Message}")
            return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Sorry, I encountered an unexpected error: {ex.Message}"; Level = "error" } }] }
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
            userMessage.ToLower().Contains("thank you") ||
            userMessage.ToLower().Contains("are you good") ||
            userMessage.ToLower().Contains("can you") ||
            userMessage.ToLower().Contains("do you") ||
            userMessage.ToLower().Contains("what is") ||
            userMessage.ToLower().Contains("how do") ||
            userMessage.ToLower().Contains("explain") ||
            userMessage.ToLower().Contains("tell me") ||
            userMessage.ToLower().Contains("what's") ||
            userMessage.ToLower().Contains("whats") ||
            userMessage.ToLower().Contains("python") ||
            userMessage.ToLower().Contains("javascript") ||
            userMessage.ToLower().Contains("typescript") ||
            userMessage.ToLower().Contains("f#") ||
            userMessage.ToLower().Contains("c#") ||
            userMessage.ToLower().Contains("java") ||
            userMessage.ToLower().Contains("go") ||
            userMessage.ToLower().Contains("rust") ||
            userMessage.ToLower().Contains("c++") ||
            userMessage.ToLower().Contains("c ") ||
            userMessage.ToLower().Contains("what issues") ||
            userMessage.ToLower().Contains("database") ||
            userMessage.ToLower().Contains("in the database")
        
        if isSimpleChat then
            // Use simple chat mode
            let llmConfig = getLLMConfig config
            let llmProvider = LLMProvider.createProvider llmConfig
            let systemPrompt = "You are Samay, an AI development assistant. Provide a single, concise, helpful response. Do not generate multiple responses or repeat yourself. Be direct and actionable."
            let! result = (llmProvider : ILLMProvider).GetCompletionAsync(systemPrompt, userMessage)
            
            match result with
            | Ok response ->
                let cleanedResponse = cleanLLMResponse response
                return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = cleanedResponse; Level = "info" } }] }
            | Error error ->
                return { Actions = [{ ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Sorry, I encountered an error: {error}"; Level = "error" } }] }
        else
            // Use enhanced agentic mode
            return! handleAgenticChat config userMessage logger None
    }

/// Plan step type for structured plan execution
type PlanStep = {
    Description: string
    Tool: string
    Arguments: Map<string, string>
    ExpectedOutcome: string
}

/// Parse arguments string into a map
let private parseArguments (argsStr: string) : Map<string, string> =
    try
        let pairs = argsStr.Split(',', StringSplitOptions.RemoveEmptyEntries)
        let mutable args = Map.empty
        
        for pair in pairs do
            let keyValue = pair.Split('=', StringSplitOptions.RemoveEmptyEntries)
            if keyValue.Length = 2 then
                let key = keyValue.[0].Trim()
                let value = keyValue.[1].Trim()
                args <- args.Add(key, value)
        
        args
    with
    | _ -> Map.empty

/// Parse a plan string into executable steps
let private parsePlanIntoSteps (plan: string) : PlanStep list =
    let lines = plan.Split('\n', StringSplitOptions.RemoveEmptyEntries)
    let mutable steps = []
    let mutable currentStep = None
    
    for line in lines do
        let trimmedLine = line.Trim()
        if trimmedLine.StartsWith("Step") || trimmedLine.StartsWith("1.") || trimmedLine.StartsWith("2.") then
            // Start a new step
            if currentStep.IsSome then
                steps <- currentStep.Value :: steps
            
            currentStep <- Some {
                Description = trimmedLine
                Tool = ""
                Arguments = Map.empty
                ExpectedOutcome = ""
            }
        elif currentStep.IsSome && not (String.IsNullOrWhiteSpace(trimmedLine)) then
            // Add to current step
            let step = currentStep.Value
            if trimmedLine.StartsWith("Tool:") then
                currentStep <- Some { step with Tool = trimmedLine.Substring(5).Trim() }
            elif trimmedLine.StartsWith("Arguments:") then
                currentStep <- Some { step with Arguments = parseArguments(trimmedLine.Substring(10).Trim()) }
            elif trimmedLine.StartsWith("Expected:") then
                currentStep <- Some { step with ExpectedOutcome = trimmedLine.Substring(9).Trim() }
            else
                // Add to description
                currentStep <- Some { step with Description = step.Description + " " + trimmedLine }
    
    // Add the last step
    if currentStep.IsSome then
        steps <- currentStep.Value :: steps
    
    steps |> List.rev

/// Execute a single plan step
let private executePlanStep (context: CommandContext) (step: PlanStep) : Async<Result<string, string>> =
    async {
        try
            // Find the tool to execute
            let availableTools = ToolRegistry.getAvailableTools()
            let tool = availableTools |> List.tryFind (fun t -> t.Name = step.Tool)
            
            match tool with
            | None ->
                return Error $"Tool '{step.Tool}' not found for step: {step.Description}"
            | Some foundTool ->
                // Execute the tool
                let! result = foundTool.Execute context.Config step.Arguments
                
                // Check if the result indicates success
                let hasError = result.Actions |> List.exists (fun action ->
                    match action.ActionType with
                    | ActionType.DisplayMessage -> 
                        let payload = unbox<DisplayMessagePayload> action.Payload
                        payload.Level = "error"
                    | _ -> false
                )
                
                if hasError then
                    return Error $"Step failed: {step.Description}"
                else
                    return Ok $"Step completed: {step.Description}"
                    
        with
        | ex ->
            return Error $"Step execution error: {ex.Message}"
    }

/// Execute a generated plan for a tracked issue
let executePlan (context: CommandContext) (issueId: string) (plan: string) : Async<Result<string, string>> =
    let planSteps = parsePlanIntoSteps plan
    let rec execSteps steps currentStep =
        async {
            match steps with
            | [] -> return Ok $"Plan execution completed after {currentStep} steps"
            | step :: remaining ->
                let! stepResult = executePlanStep context step
                match stepResult with
                | Error err -> return Error err
                | Ok _ -> return! execSteps remaining (currentStep + 1)
        }
    
    execSteps planSteps 0
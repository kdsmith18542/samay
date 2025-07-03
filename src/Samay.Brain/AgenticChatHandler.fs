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

/// Enhanced router response with tool chaining support
[<CLIMutable>]
type EnhancedRouterResponse = {
    Tool: string
    Arguments: Map<string, string>
    NextSteps: string list option
    Context: Map<string, string> option
}

/// Tool execution context for stateful operations
type ToolExecutionContext = {
    ToolName: string
    Arguments: Map<string, string>
    PreviousResults: JsonResult list
    UserContext: Map<string, string>
    SessionId: string
}

/// Advanced agentic chat handler
module AgenticChatHandler =
    
    /// Generate a unique session ID for tracking conversation state
    let private generateSessionId () : string =
        Guid.NewGuid().ToString("N")[..8]
    
    /// Step 1: Enhanced Dynamic Prompt Generation & Intent Recognition
    let private generateRouterPrompt (userMessage: string) (availableTools: ToolDefinition list) (context: ToolExecutionContext option) : string =
        let toolsDescription = generateToolsPrompt availableTools
        
        let contextInfo = 
            match context with
            | Some ctx when not ctx.PreviousResults.IsEmpty ->
                let lastResult = ctx.PreviousResults.Head
                let resultSummary = 
                    lastResult.Actions
                    |> List.map (fun action ->
                        match action with
                        | DisplayMessage payload -> $"Message: {payload.Message}"
                        | DisplayDiff payload -> $"Modified: {payload.FilePath}"
                        | RenderIssueList payload -> "Issues analyzed"
                    )
                    |> String.concat "; "
                $"\n\nPrevious context: Last tool '{ctx.ToolName}' executed with result: {resultSummary}"
            | _ -> ""
        
        $"""You are an intelligent routing agent with advanced tool selection capabilities. Your job is to analyze the user's request and determine which tool should be used, considering the conversation context.

The available tools are:
{toolsDescription}

{contextInfo}

Based on the user's request, select the most appropriate tool and extract its arguments. Consider:
1. The user's intent and desired outcome
2. Previous tool execution results if available
3. Whether multiple tools might be needed in sequence
4. The most efficient way to accomplish the task

User Request: {userMessage}

Respond with JSON in this exact format:
{{
  "tool": "tool_name",
  "arguments": {{
    "arg1": "value1",
    "arg2": "value2"
  }},
  "nextSteps": ["optional", "next", "tools", "if", "needed"],
  "context": {{
    "reasoning": "why this tool was chosen",
    "expected_outcome": "what this tool will accomplish"
  }}
}}

If no tool is needed or the request is conversational, respond with:
{{
  "tool": "none",
  "arguments": {{}},
  "nextSteps": [],
  "context": {{
    "reasoning": "conversational response needed"
  }}
}}"""
    
    /// Step 2: Parse enhanced router response
    let private parseRouterResponse (response: string) : Result<EnhancedRouterResponse, string> =
        try
            let options = JsonSerializerOptions()
            options.PropertyNameCaseInsensitive <- true
            let routerResponse = JsonSerializer.Deserialize<EnhancedRouterResponse>(response, options)
            Ok routerResponse
        with
        | ex -> Error $"Failed to parse router response: {ex.Message}"
    
    /// Step 3: Enhanced argument validation with intelligent follow-up questions
    let private validateAndHandleMissingArgs (tool: ToolDefinition) (args: Map<string, string>) (userMessage: string) (context: ToolExecutionContext option) : Result<Map<string, string>, string> =
        match validateToolArguments tool args with
        | Ok validatedArgs -> Ok validatedArgs
        | Error missingArgs ->
            // Enhanced follow-up question generation
            let missingArgNames = 
                tool.Arguments 
                |> List.filter (fun arg -> arg.IsRequired && not (args.ContainsKey(arg.Name)))
                |> List.map (fun arg -> arg.Name)
            
            let contextHint = 
                match context with
                | Some ctx when not ctx.PreviousResults.IsEmpty ->
                    let lastResult = ctx.PreviousResults.Head
                    let lastAction = lastResult.Actions.Head
                    match lastAction with
                    | DisplayMessage payload -> $" Based on the previous result: {payload.Message}"
                    | DisplayDiff payload -> $" Based on the file we just modified: {payload.FilePath}"
                    | RenderIssueList payload -> " Based on the issues we just analyzed"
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
    let private executeTool (tool: ToolDefinition) (args: Map<string, string>) (config: AppConfig) (context: ToolExecutionContext option) : Async<JsonResult> =
        async {
            try
                let! result = tool.Execute config args
                
                // Add context information to the result
                let enhancedActions = 
                    match context with
                    | Some ctx when not ctx.PreviousResults.IsEmpty ->
                        // Add context awareness to the result
                        let contextAction = DisplayMessage { 
                            Message = $"Executed {tool.Name} as part of a multi-step workflow. Previous step: {ctx.ToolName}"; 
                            Level = "info" 
                        }
                        contextAction :: result.Actions
                    | _ -> result.Actions
                
                return { Actions = enhancedActions }
            with
            | ex -> 
                return { 
                    Actions = [
                        DisplayMessage { 
                            Message = $"Error executing {tool.Name}: {ex.Message}"; 
                            Level = "error" 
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
                match action with
                | DisplayMessage payload -> $"Message: {payload.Message}"
                | DisplayDiff payload -> $"Diff for {payload.FilePath}"
                | RenderIssueList payload -> "Issue list rendered"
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
                            match action with
                            | DisplayMessage payload -> payload.Message
                            | DisplayDiff payload -> $"Modified {payload.FilePath}"
                            | RenderIssueList payload -> "Analyzed issues"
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
                match action with
                | DisplayMessage payload -> payload.Level = "error"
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
                let availableTools = getAvailableTools()
                logger.LogInformation($"Loaded {availableTools.Length} available tools")
                
                // Step 1: Generate enhanced router prompt
                let routerPrompt = generateRouterPrompt userMessage availableTools (Some context)
                logger.LogInformation("Generated enhanced router prompt")
                
                // Call router LLM
                let llmConfig = getLLMConfig config
                let llmProvider = createProvider llmConfig
                let! routerResult = llmProvider.GetCompletionAsync("You are an intelligent routing agent.", routerPrompt)
                
                match routerResult with
                | Error error ->
                    logger.LogError($"Router LLM failed: {error}")
                    return { Actions = [DisplayMessage { Message = $"Sorry, I encountered an error while processing your request: {error}"; Level = "error" }] }
                
                | Ok routerResponse ->
                    logger.LogInformation($"Router response: {routerResponse}")
                    
                    // Step 2: Parse enhanced router response
                    match parseRouterResponse routerResponse with
                    | Error parseError ->
                        logger.LogError($"Failed to parse router response: {parseError}")
                        return { Actions = [DisplayMessage { Message = "I'm having trouble understanding how to help with that request. Could you try rephrasing it?"; Level = "error" }] }
                    
                    | Ok parsedResponse ->
                        // Handle conversational responses
                        if parsedResponse.Tool.ToLower() = "none" then
                            let! conversationResult = llmProvider.GetCompletionAsync(
                                "You are Samay, an AI development assistant. Be helpful, concise, and provide actionable advice.",
                                userMessage
                            )
                            match conversationResult with
                            | Ok response ->
                                return { Actions = [DisplayMessage { Message = response; Level = "info" }] }
                            | Error error ->
                                return { Actions = [DisplayMessage { Message = $"Sorry, I encountered an error: {error}"; Level = "error" }] }
                        else
                            logger.LogInformation($"Parsed tool: {parsedResponse.Tool}")
                            
                            // Find the selected tool
                            match findTool parsedResponse.Tool availableTools with
                            | None ->
                                logger.LogError($"Tool not found: {parsedResponse.Tool}")
                                return { Actions = [DisplayMessage { Message = $"I don't have a tool called '{parsedResponse.Tool}'. Could you try a different approach?"; Level = "error" }] }
                            
                            | Some tool ->
                                logger.LogInformation($"Found tool: {tool.Name}")
                                
                                // Update context
                                context <- { context with ToolName = tool.Name; Arguments = parsedResponse.Arguments }
                                
                                // Step 3: Enhanced argument validation
                                match validateAndHandleMissingArgs tool parsedResponse.Arguments userMessage (Some context) with
                                | Error missingArgsMessage ->
                                    logger.LogInformation($"Missing arguments, asking for clarification: {missingArgsMessage}")
                                    return { Actions = [DisplayMessage { Message = missingArgsMessage; Level = "info" }] }
                                
                                | Ok validatedArgs ->
                                    logger.LogInformation($"Arguments validated, executing tool: {tool.Name}")
                                    
                                    // Step 4: Execute tool
                                    let! executionResult = executeTool tool validatedArgs config (Some context)
                                    logger.LogInformation($"Tool execution completed")
                                    
                                    // Update context with result
                                    context <- { context with PreviousResults = executionResult :: context.PreviousResults }
                                    
                                    // Step 5: Enhanced response synthesis
                                    let synthesisPrompt = generateResponseSynthesisPrompt tool.Name validatedArgs executionResult (Some context) parsedResponse.NextSteps
                                    let! synthesisResult = llmProvider.GetCompletionAsync("You are a helpful AI assistant.", synthesisPrompt)
                                    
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
                                            return { Actions = [DisplayMessage { Message = synthesizedResponse + nextStepsMsg; Level = "info" }] }
                                        else
                                            return { Actions = [DisplayMessage { Message = synthesizedResponse; Level = "info" }] }
                
            with
            | ex ->
                logger.LogError($"Unexpected error in enhanced agentic chat: {ex.Message}")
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
                let availableTools = getAvailableTools()
                let tool = availableTools |> List.tryFind (fun t -> t.Name = step.Tool)
                
                match tool with
                | None ->
                    return Error $"Tool '{step.Tool}' not found for step: {step.Description}"
                | Some foundTool ->
                    // Execute the tool
                    let! result = foundTool.Execute context.Config step.Arguments
                    
                    // Check if the result indicates success
                    let hasError = result.Actions |> List.exists (fun action ->
                        match action with
                        | DisplayMessage payload -> payload.Level = "error"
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
                | [] ->
                    // Update issue status to completed
                    Database.updateTrackedIssueStatus context.Config issueId "completed"
                    let successMessage = $"Plan executed successfully for issue {issueId}. Completed {planSteps.Length} steps."
                    context.Logger.LogInformation(successMessage)
                    return Ok successMessage
                | step :: rest ->
                    context.Logger.LogInformation($"Executing step {currentStep}: {step.Description}")
                    let! stepResult = executePlanStep context step
                    match stepResult with
                    | Ok result ->
                        context.Logger.LogInformation($"Step {currentStep} completed successfully: {result}")
                        return! execSteps rest (currentStep + 1)
                    | Error error ->
                        context.Logger.LogError($"Step {currentStep} failed: {error}")
                        return Error $"Plan execution failed at step {currentStep}: {error}"
            }
        execSteps planSteps 1
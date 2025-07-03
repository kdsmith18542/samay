module Samay.Brain.ToolRegistry

open System
open System.Collections.Generic
open System.IO
open Samay.Brain
open Samay.Brain.Types
open Samay.Brain.Shared
open Commands
open Commands.FileSystemHandler
open Samay.Brain.LLMProvider
open Samay.Brain.Config

/// Argument schema for tool parameters
[<CLIMutable>]
type ArgumentSchema = {
    Name: string
    Description: string
    IsRequired: bool
    Type: string // "string", "int", "file_path", "directory_path"
}

/// Tool definition with execution function
type ToolDefinition = {
    Name: string
    Description: string
    Arguments: ArgumentSchema list
    Execute: (AppConfig -> Map<string, string> -> Async<JsonResult>)
}

/// Tool registry module
let getLLMConfig (config: AppConfig) : LLMConfig =
    Shared.getLLMConfig config

/// Creates a refactor tool definition
let createRefactorTool () : ToolDefinition = {
    Name = "refactor"
    Description = "Refactor a specific code file to improve readability, maintainability, and performance"
    Arguments = [
        { Name = "file"; Description = "The relative path to the file to be refactored"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let filePath = args.["file"]
            let context = CommandHandler.createCommandContext config filePath "refactor"
            let! action = CommandHandler.handleRefactorCommand context filePath
            return { Actions = [action] }
        }
}

/// Creates a review tool definition
let createReviewTool () : ToolDefinition = {
    Name = "review"
    Description = "Review code quality, security, and best practices in a specific file"
    Arguments = [
        { Name = "file"; Description = "The relative path to the file to be reviewed"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let filePath = args.["file"]
            let context = CommandHandler.createCommandContext config filePath "review"
            let! action = CommandHandler.handleReviewCommand context filePath
            return { Actions = [action] }
        }
}

/// Creates an explain tool definition
let createExplainTool () : ToolDefinition = {
    Name = "explain"
    Description = "Explain the code in a specific file in detail"
    Arguments = [
        { Name = "file"; Description = "The relative path to the file to be explained"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let filePath = args.["file"]
            let context = CommandHandler.createCommandContext config filePath "explain"
            let! action = CommandHandler.handleExplainCommand context filePath
            return { Actions = [action] }
        }
}

/// Creates a generate tool definition
let createGenerateTool () : ToolDefinition = {
    Name = "generate"
    Description = "Generate code based on a prompt"
    Arguments = [
        { Name = "prompt"; Description = "The prompt describing what code to generate"; IsRequired = true; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let prompt = args.["prompt"]
            let context = CommandHandler.createCommandContext config "" "generate"
            let! action = CommandHandler.handleGenerateCommand context prompt
            return { Actions = [action] }
        }
}

/// Creates a test tool definition
let createTestTool () : ToolDefinition = {
    Name = "test"
    Description = "Generate or run tests for a specific file"
    Arguments = [
        { Name = "file"; Description = "The relative path to the file to test"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let filePath = args.["file"]
            let context = CommandHandler.createCommandContext config filePath "test"
            let! action = CommandHandler.handleTestCommand context filePath
            return { Actions = [action] }
        }
}

/// Creates a search tool definition
let createSearchTool () : ToolDefinition = {
    Name = "search"
    Description = "Search the project database semantically for relevant code and documentation"
    Arguments = [
        { Name = "query"; Description = "The search query"; IsRequired = true; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let query = args.["query"]
            let context = CommandHandler.createCommandContext config "" "search"
            let! action = CommandHandler.handleSearchCommand context query
            return { Actions = [action] }
        }
}

/// Creates a web search tool definition
let createWebSearchTool () : ToolDefinition = {
    Name = "websearch"
    Description = "Search the web for external resources, GitHub repositories, and documentation"
    Arguments = [
        { Name = "query"; Description = "The web search query"; IsRequired = true; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let query = args.["query"]
            let context = CommandHandler.createCommandContext config "" "websearch"
            let! action = CommandHandler.handleWebSearchCommand context query
            return { Actions = [action] }
        }
}

/// Creates an issues tool definition
let createIssuesTool () : ToolDefinition = {
    Name = "issues"
    Description = "Analyze a project for potential issues and problems"
    Arguments = [
        { Name = "project"; Description = "The project path to analyze"; IsRequired = true; Type = "directory_path" }
    ]
    Execute = fun config args ->
        async {
            let projectPath = args.["project"]
            let context = CommandHandler.createCommandContext config projectPath "issues"
            let! action = CommandHandler.handleIssuesCommand context projectPath
            return { Actions = [action] }
        }
}

/// Creates an index project tool definition
let createIndexProjectTool () : ToolDefinition = {
    Name = "indexproject"
    Description = "Index a project directory for semantic search and analysis"
    Arguments = [
        { Name = "directory"; Description = "The directory path to index"; IsRequired = true; Type = "directory_path" }
    ]
    Execute = fun config args ->
        async {
            let directoryPath = args.["directory"]
            let context = CommandHandler.createCommandContext config directoryPath "indexproject"
            let! action = CommandHandler.handleIndexProjectCommand context directoryPath
            return { Actions = [action] }
        }
}

/// Creates a curate tool definition
let createCurateTool () : ToolDefinition = {
    Name = "curate"
    Description = "Curate and save code snippets with descriptions for future reference"
    Arguments = [
        { Name = "file"; Description = "The file to curate"; IsRequired = true; Type = "file_path" }
        { Name = "description"; Description = "Description of the code snippet"; IsRequired = true; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let filePath = args.["file"]
            let description = args.["description"]
            let context = CommandHandler.createCommandContext config filePath "curate"
            let! action = CommandHandler.handleCurateCommand context filePath description
            return { Actions = [action] }
        }
}

/// Creates a docstring tool definition
let createDocstringTool () : ToolDefinition = {
    Name = "docstring"
    Description = "Generate documentation for functions or classes in a file"
    Arguments = [
        { Name = "file"; Description = "The file containing the function/class"; IsRequired = true; Type = "file_path" }
        { Name = "function"; Description = "The function name (optional)"; IsRequired = false; Type = "string" }
        { Name = "line"; Description = "The line number (optional)"; IsRequired = false; Type = "int" }
    ]
    Execute = fun config args ->
        async {
            let filePath = args.["file"]
            let functionName = if args.ContainsKey("function") then Some args.["function"] else None
            let lineNumber = if args.ContainsKey("line") then Some (int args.["line"]) else None
            let context = CommandHandler.createCommandContext config filePath "docstring"
            let! action = CommandHandler.handleDocstringCommand context filePath functionName lineNumber
            return { Actions = [action] }
        }
}

/// Creates a list directory tool definition
let createListDirectoryTool () : ToolDefinition = {
    Name = "list_directory"
    Description = "List the contents of a directory"
    Arguments = [
        { Name = "path"; Description = "The directory path to list"; IsRequired = true; Type = "directory_path" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let context = CommandHandler.createCommandContext config path "list_directory"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (ListDirectory path)
            return { Actions = [action] }
        }
}

/// Creates a read file tool definition
let createReadFileTool () : ToolDefinition = {
    Name = "read_file"
    Description = "Read the content of a file (max 2MB)"
    Arguments = [
        { Name = "path"; Description = "The file path to read"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let context = CommandHandler.createCommandContext config path "read_file"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (ReadFile path)
            return { Actions = [action] }
        }
}

/// Creates a create empty file tool definition
let createCreateEmptyFileTool () : ToolDefinition = {
    Name = "create_empty_file"
    Description = "Create a new empty file"
    Arguments = [
        { Name = "path"; Description = "The file path to create"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let context = CommandHandler.createCommandContext config path "create_empty_file"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (CreateEmptyFile path)
            return { Actions = [action] }
        }
}

/// Creates an append to file tool definition
let createAppendToFileTool () : ToolDefinition = {
    Name = "append_to_file"
    Description = "Append content to an existing file"
    Arguments = [
        { Name = "path"; Description = "The file path to append to"; IsRequired = true; Type = "file_path" }
        { Name = "content"; Description = "The content to append"; IsRequired = true; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let content = args.["content"]
            let context = CommandHandler.createCommandContext config path "append_to_file"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (AppendToFile (path, content))
            return { Actions = [action] }
        }
}

/// Creates an overwrite file tool definition
let createOverwriteFileTool () : ToolDefinition = {
    Name = "overwrite_file"
    Description = "Overwrite the content of a file"
    Arguments = [
        { Name = "path"; Description = "The file path to overwrite"; IsRequired = true; Type = "file_path" }
        { Name = "content"; Description = "The new content"; IsRequired = true; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let content = args.["content"]
            let context = CommandHandler.createCommandContext config path "overwrite_file"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (OverwriteFile (path, content))
            return { Actions = [action] }
        }
}

/// Creates a create directory tool definition
let createCreateDirectoryTool () : ToolDefinition = {
    Name = "create_directory"
    Description = "Create a new directory"
    Arguments = [
        { Name = "path"; Description = "The directory path to create"; IsRequired = true; Type = "directory_path" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let context = CommandHandler.createCommandContext config path "create_directory"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (CreateDirectory path)
            return { Actions = [action] }
        }
}

/// Creates a find files tool definition
let createFindFilesTool () : ToolDefinition = {
    Name = "find_files"
    Description = "Find files matching a pattern"
    Arguments = [
        { Name = "pattern"; Description = "The file pattern to search for (e.g., *.txt)"; IsRequired = true; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let pattern = args.["pattern"]
            let context = CommandHandler.createCommandContext config "" "find_files"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (FindFiles pattern)
            return { Actions = [action] }
        }
}

/// Creates a file exists tool definition
let createFileExistsTool () : ToolDefinition = {
    Name = "file_exists"
    Description = "Check if a file exists"
    Arguments = [
        { Name = "path"; Description = "The file path to check"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let context = CommandHandler.createCommandContext config path "file_exists"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (FileExists path)
            return { Actions = [action] }
        }
}

/// Creates a directory exists tool definition
let createDirectoryExistsTool () : ToolDefinition = {
    Name = "directory_exists"
    Description = "Check if a directory exists"
    Arguments = [
        { Name = "path"; Description = "The directory path to check"; IsRequired = true; Type = "directory_path" }
    ]
    Execute = fun config args ->
        async {
            let path = args.["path"]
            let context = CommandHandler.createCommandContext config path "directory_exists"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (DirectoryExists path)
            return { Actions = [action] }
        }
}

/// Creates a move file tool definition
let createMoveFileTool () : ToolDefinition = {
    Name = "move_file"
    Description = "Move or rename a file from source to destination"
    Arguments = [
        { Name = "sourcePath"; Description = "The source file path to move"; IsRequired = true; Type = "file_path" }
        { Name = "destinationPath"; Description = "The destination file path"; IsRequired = true; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let sourcePath = args.["sourcePath"]
            let destinationPath = args.["destinationPath"]
            let context = CommandHandler.createCommandContext config sourcePath "move_file"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (MoveFile (sourcePath, destinationPath))
            return { Actions = [action] }
        }
}

/// Get all available tools
let getAvailableTools () : ToolDefinition list = [
    createRefactorTool()
    createReviewTool()
    createExplainTool()
    createGenerateTool()
    createTestTool()
    createSearchTool()
    createWebSearchTool()
    createIssuesTool()
    createIndexProjectTool()
    createCurateTool()
    createDocstringTool()
    // Filesystem tools
    createListDirectoryTool()
    createReadFileTool()
    createCreateEmptyFileTool()
    createAppendToFileTool()
    createOverwriteFileTool()
    createCreateDirectoryTool()
    createFindFilesTool()
    createFileExistsTool()
    createDirectoryExistsTool()
    createMoveFileTool()
]

/// Find a tool by name
let findTool (name: string) (tools: ToolDefinition list) : ToolDefinition option =
    tools |> List.tryFind (fun tool -> tool.Name.ToLower() = name.ToLower())

/// Validate tool arguments
let validateToolArguments (tool: ToolDefinition) (args: Map<string, string>) : Result<Map<string, string>, string> =
    let requiredArgs = tool.Arguments |> List.filter (fun arg -> arg.IsRequired)
    let missingArgs = requiredArgs |> List.filter (fun arg -> not (args.ContainsKey(arg.Name)))
    
    if missingArgs.IsEmpty then
        Ok args
    else
        let missingNames = missingArgs |> List.map (fun arg -> arg.Name) |> String.concat ", "
        Error $"Missing required arguments: {missingNames}"

/// Generate tool description for LLM prompt
let generateToolDescription (tool: ToolDefinition) : string =
    let argsDesc = 
        tool.Arguments 
        |> List.map (fun arg -> 
            let required = if arg.IsRequired then " (required)" else " (optional)"
            $"- {arg.Name}: {arg.Description}{required}")
        |> String.concat "\n"
    
    $"**{tool.Name}**: {tool.Description}\n{argsDesc}"

/// Generate complete tools list for LLM prompt
let generateToolsPrompt (tools: ToolDefinition list) : string =
    tools 
    |> List.map generateToolDescription
    |> String.concat "\n\n" 
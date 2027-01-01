module Samay.Brain.ToolRegistry

open System
open System.Collections.Generic
open System.IO
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.Commands
open Samay.Brain.Commands.FileSystemHandler
open Samay.Brain.LLMProvider
open Samay.Brain.Shared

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
    Execute: AppConfig -> Map<string, string> -> Async<JsonResult>
}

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
            let context = Commands.CommandHandler.createCommandContext config filePath "refactor"
            let! action = Commands.CommandHandler.handleRefactorCommand context filePath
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
            let context = Commands.CommandHandler.createCommandContext config filePath "review"
            let! action = Commands.CommandHandler.handleReviewCommand context filePath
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
            let context = Commands.CommandHandler.createCommandContext config filePath "explain"
            let! action = Commands.CommandHandler.handleExplainCommand context filePath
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
            let context = Commands.CommandHandler.createCommandContext config "" "generate"
            let! action = Commands.CommandHandler.handleGenerateCommand context prompt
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
            let context = Commands.CommandHandler.createCommandContext config filePath "test"
            let! action = Commands.CommandHandler.handleTestCommand context filePath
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
            let context = Commands.CommandHandler.createCommandContext config "" "search"
            let! action = Commands.CommandHandler.handleSearchCommand context query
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
            let context = Commands.CommandHandler.createCommandContext config "" "websearch"
            let! action = Commands.CommandHandler.handleWebSearchCommand context query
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
            let context = Commands.CommandHandler.createCommandContext config projectPath "issues"
            let! action = Commands.CommandHandler.handleIssuesCommand context projectPath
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
            let context = Commands.CommandHandler.createCommandContext config directoryPath "indexproject"
            let! action = Commands.CommandHandler.handleIndexProjectCommand context directoryPath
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
            let context = Commands.CommandHandler.createCommandContext config filePath "curate"
            let! action = Commands.CommandHandler.handleCurateCommand context filePath description
            return { Actions = [action] }
        }
}

/// Creates a docstring tool definition
let createDocstringTool () : ToolDefinition = {
    Name = "docstring"
    Description = "Generate documentation for functions and classes"
    Arguments = [
        { Name = "file"; Description = "The file containing the function/class"; IsRequired = true; Type = "file_path" }
        { Name = "functionName"; Description = "The function/class name to document"; IsRequired = true; Type = "string" }
        { Name = "lineNumber"; Description = "The line number of the function/class"; IsRequired = true; Type = "int" }
    ]
    Execute = fun config args ->
        async {
            let filePath = args.["file"]
            let functionName = args.["functionName"]
            let lineNumber = int args.["lineNumber"]
            let context = Commands.CommandHandler.createCommandContext config filePath "docstring"
            let! action = Commands.CommandHandler.handleDocstringCommand context filePath (Some functionName) (Some lineNumber)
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
            let context = Commands.CommandHandler.createCommandContext config path "list_directory"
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
            let context = Commands.CommandHandler.createCommandContext config path "read_file"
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
            let context = Commands.CommandHandler.createCommandContext config path "create_empty_file"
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
            let context = Commands.CommandHandler.createCommandContext config path "append_to_file"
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
            let context = Commands.CommandHandler.createCommandContext config path "overwrite_file"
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
            let context = Commands.CommandHandler.createCommandContext config path "create_directory"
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
            let context = Commands.CommandHandler.createCommandContext config "" "find_files"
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
            let context = Commands.CommandHandler.createCommandContext config path "file_exists"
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
            let context = Commands.CommandHandler.createCommandContext config path "directory_exists"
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
            let context = Commands.CommandHandler.createCommandContext config sourcePath "move_file"
            let! action = FileSystemHandler.handleFileSystemCommand (Directory.GetCurrentDirectory()) context (MoveFile (sourcePath, destinationPath))
            return { Actions = [action] }
        }
}

/// Creates a web crawl tool definition
let createWebCrawlTool () : ToolDefinition = {
    Name = "web_crawl"
    Description = "Crawl a website and extract its content, links, and structure"
    Arguments = [
        { Name = "url"; Description = "The URL of the website to crawl"; IsRequired = true; Type = "string" }
        { Name = "maxPages"; Description = "Maximum number of pages to crawl (default: 10)"; IsRequired = false; Type = "int" }
        { Name = "depth"; Description = "Maximum depth of crawling (default: 2)"; IsRequired = false; Type = "int" }
    ]
    Execute = fun config args ->
        async {
            let url = args.["url"]
            let maxPages = if args.ContainsKey("maxPages") then int args.["maxPages"] else 10
            let depth = if args.ContainsKey("depth") then int args.["depth"] else 2
            let context = Commands.CommandHandler.createCommandContext config "" "web_crawl"
            let! action = Commands.CommandHandler.handleWebCrawlCommandWrapper context url maxPages depth
            return { Actions = [action] }
        }
}

/// Creates a web scrape tool definition
let createWebScrapeTool () : ToolDefinition = {
    Name = "web_scrape"
    Description = "Scrape content from a specific web page"
    Arguments = [
        { Name = "url"; Description = "The URL of the web page to scrape"; IsRequired = true; Type = "string" }
        { Name = "selector"; Description = "CSS selector to extract specific content (optional)"; IsRequired = false; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let url = args.["url"]
            let selector = if args.ContainsKey("selector") then Some args.["selector"] else None
            let context = Commands.CommandHandler.createCommandContext config "" "web_scrape"
            let! action = Commands.CommandHandler.handleWebScrapeCommandWrapper context url selector
            return { Actions = [action] }
        }
}

/// Creates a web extract links tool definition
let createWebExtractLinksTool () : ToolDefinition = {
    Name = "web_extract_links"
    Description = "Extract all links from a web page"
    Arguments = [
        { Name = "url"; Description = "The URL of the web page to extract links from"; IsRequired = true; Type = "string" }
        { Name = "filter"; Description = "Filter links by pattern (e.g., '*.pdf', 'api/*') (optional)"; IsRequired = false; Type = "string" }
    ]
    Execute = fun config args ->
        async {
            let url = args.["url"]
            let filter = if args.ContainsKey("filter") then Some args.["filter"] else None
            let context = Commands.CommandHandler.createCommandContext config "" "web_extract_links"
            let! action = Commands.CommandHandler.handleWebExtractLinksCommandWrapper context url filter
            return { Actions = [action] }
        }
}

/// Creates a web download tool definition
let createWebDownloadTool () : ToolDefinition = {
    Name = "web_download"
    Description = "Download a file from a URL"
    Arguments = [
        { Name = "url"; Description = "The URL of the file to download"; IsRequired = true; Type = "string" }
        { Name = "destination"; Description = "Local path to save the file (optional)"; IsRequired = false; Type = "file_path" }
    ]
    Execute = fun config args ->
        async {
            let url = args.["url"]
            let destination = if args.ContainsKey("destination") then Some args.["destination"] else None
            let context = Commands.CommandHandler.createCommandContext config "" "web_download"
            let! action = Commands.CommandHandler.handleWebDownloadCommandWrapper context url destination
            return { Actions = [action] }
        }
}

/// Creates a database query tool definition
let createDatabaseQueryTool () : ToolDefinition = {
    Name = "databasequery"
    Description = "Execute a database query and return results"
    Arguments = [ { Name = "query"; Description = "SQL query to execute (SELECT only for security)"; IsRequired = true; Type = "string" } ]
    Execute = fun config args ->
        async {
            let query = args.["query"]
            let context = Commands.CommandHandler.createCommandContext config "" "databasequery"
            let! action = Commands.CommandHandler.handleDatabaseQueryCommand context query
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
    // Database tools
    createDatabaseQueryTool()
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
    // Database tools
    createDatabaseQueryTool()
    // Web crawling tools
    createWebCrawlTool()
    createWebScrapeTool()
    createWebExtractLinksTool()
    createWebDownloadTool()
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
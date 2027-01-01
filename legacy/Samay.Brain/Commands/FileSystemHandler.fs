module Samay.Brain.Commands.FileSystemHandler

open System
open System.IO
open Samay.Brain.Types
open Samay.Brain.Shared
open Samay.Brain.Tools.FileSystem
open Samay.Brain.Config

/// File system command types
type FileSystemCommand =
    | ListDirectory of path: string
    | ReadFile of path: string
    | CreateEmptyFile of path: string
    | AppendToFile of path: string * content: string
    | OverwriteFile of path: string * content: string
    | CreateDirectory of path: string
    | FindFiles of pattern: string
    | FileExists of path: string
    | DirectoryExists of path: string
    | MoveFile of sourcePath: string * destinationPath: string

/// Handle file system commands
let handleFileSystemCommand (workingDir: string) (context: CommandContext) (operation: FileSystemCommand) : Async<Action> =
    async {
        let logger = context.Logger
        
        try
            match operation with
            | ListDirectory path ->
                logger.LogInformation($"Listing directory: {path}")
                match listDirectory workingDir path with
                | Ok items ->
                    let itemList = items |> List.map (fun item -> $"  - {Path.GetFileName(item)}") |> String.concat "\n"
                    let message = $"Directory '{path}' contains {items.Length} items:\n{itemList}"
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = message; Level = "info" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error listing directory: {err}"; Level = "error" } }
            
            | ReadFile path ->
                logger.LogInformation($"Reading file: {path}")
                match readFile workingDir path with
                | Ok content ->
                    let preview = if content.Length > 500 then content.Substring(0, 500) + "..." else content
                    let message = $"File '{path}' content ({content.Length} bytes):\n\n{preview}"
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = message; Level = "info" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error reading file: {err}"; Level = "error" } }
            
            | CreateEmptyFile path ->
                logger.LogInformation($"Creating empty file: {path}")
                match createEmptyFile workingDir path with
                | Ok _ ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Created empty file: {path}"; Level = "success" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error creating file: {err}"; Level = "error" } }
            
            | AppendToFile (path, content) ->
                logger.LogInformation($"Appending to file: {path} ({content.Length} bytes)")
                match appendToFile workingDir path content with
                | Ok _ ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Appended {content.Length} bytes to file: {path}"; Level = "success" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error appending to file: {err}"; Level = "error" } }
            
            | OverwriteFile (path, content) ->
                logger.LogInformation($"Overwriting file: {path} ({content.Length} bytes)")
                match overwriteFile workingDir path content with
                | Ok _ ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Overwrote file: {path} with {content.Length} bytes"; Level = "success" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error overwriting file: {err}"; Level = "error" } }
            
            | CreateDirectory path ->
                logger.LogInformation($"Creating directory: {path}")
                match createDirectory workingDir path with
                | Ok _ ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Created directory: {path}"; Level = "success" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error creating directory: {err}"; Level = "error" } }
            
            | FindFiles pattern ->
                logger.LogInformation($"Finding files with pattern: {pattern}")
                match findFiles workingDir pattern with
                | Ok files ->
                    let fileList = files |> List.map (fun file -> $"  - {file}") |> String.concat "\n"
                    let message = $"Found {files.Length} files matching '{pattern}':\n{fileList}"
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = message; Level = "info" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error finding files: {err}"; Level = "error" } }
            
            | FileExists path ->
                logger.LogInformation($"Checking if file exists: {path}")
                match fileExists workingDir path with
                | Ok exists ->
                    let message = if exists then $"File exists: {path}" else $"File does not exist: {path}"
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = message; Level = "info" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error checking file existence: {err}"; Level = "error" } }
            
            | DirectoryExists path ->
                logger.LogInformation($"Checking if directory exists: {path}")
                match directoryExists workingDir path with
                | Ok exists ->
                    let message = if exists then $"Directory exists: {path}" else $"Directory does not exist: {path}"
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = message; Level = "info" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error checking directory existence: {err}"; Level = "error" } }
            
            | MoveFile (sourcePath, destinationPath) ->
                logger.LogInformation($"Moving file from {sourcePath} to {destinationPath}")
                match moveFile workingDir sourcePath destinationPath with
                | Ok _ ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Moved file from {sourcePath} to {destinationPath}"; Level = "success" } }
                | Error err ->
                    return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Error moving file: {err}"; Level = "error" } }
        
        with ex ->
            logger.LogError($"Unexpected error in file system command: {ex.Message}")
            return { ActionType = ActionType.DisplayMessage; Payload = box { Message = $"Unexpected error: {ex.Message}"; Level = "error" } }
    }

/// Parse file system command from string arguments
let parseFileSystemCommand (args: string list) : Result<FileSystemCommand, string> =
    match args with
    | "list" :: path :: _ ->
        Ok (ListDirectory path)
    
    | "read" :: path :: _ ->
        Ok (ReadFile path)
    
    | "create" :: "file" :: path :: _ ->
        Ok (CreateEmptyFile path)
    
    | "append" :: path :: content :: _ ->
        Ok (AppendToFile (path, content))
    
    | "overwrite" :: path :: content :: _ ->
        Ok (OverwriteFile (path, content))
    
    | "create" :: "dir" :: path :: _ ->
        Ok (CreateDirectory path)
    
    | "find" :: pattern :: _ ->
        Ok (FindFiles pattern)
    
    | "exists" :: "file" :: path :: _ ->
        Ok (FileExists path)
    
    | "exists" :: "dir" :: path :: _ ->
        Ok (DirectoryExists path)
    
    | "move" :: sourcePath :: destinationPath :: _ ->
        Ok (MoveFile (sourcePath, destinationPath))
    
    | _ ->
        Error "Invalid file system command. Available commands: list, read, create file, append, overwrite, create dir, find, exists file, exists dir, move"

/// Get help text for file system commands
let getFileSystemHelp () : string =
    """
File System Commands:
  list <path>                    - List directory contents
  read <path>                    - Read file content (max 2MB)
  create file <path>             - Create empty file
  append <path> <content>        - Append content to file
  overwrite <path> <content>     - Overwrite file content
  create dir <path>              - Create directory
  find <pattern>                 - Find files by pattern
  exists file <path>             - Check if file exists
  exists dir <path>              - Check if directory exists
  move <sourcePath> <destinationPath> - Move file

Security: All operations are sandboxed to the project root directory.
Size limits: Files and content are limited to 2MB.
""" 
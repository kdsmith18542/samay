module Samay.Brain.Tools.FileSystem

open System
open System.IO
open System.Text.RegularExpressions
open Samay.Brain.Config

/// Maximum file size for read/write operations (2MB)
let MAX_FILE_SIZE = 2L * 1024L * 1024L

/// Maximum content size for write operations (2MB)
let MAX_CONTENT_SIZE = 2L * 1024L * 1024L

/// Security: Check if path is within allowed directory (project root)
let isPathAllowed (basePath: string) (targetPath: string) : bool =
    try
        let fullBasePath = Path.GetFullPath(basePath)
        let fullTargetPath = Path.GetFullPath(targetPath)
        fullTargetPath.StartsWith(fullBasePath, StringComparison.OrdinalIgnoreCase)
    with _ -> false

/// Security: Check for path traversal attacks
let hasPathTraversal (path: string) : bool =
    let normalizedPath = path.Replace('\\', '/')
    normalizedPath.Contains("/../") || normalizedPath.Contains("..\\")

/// Security: Validate file path with safety checks
let validateFilePath (basePath: string) (filePath: string) : Result<string, string> =
    if hasPathTraversal filePath then
        Error "Path traversal not allowed"
    elif not (isPathAllowed basePath filePath) then
        Error "Path outside allowed directory"
    else
        Ok filePath

/// Get file size safely
let getFileSize (filePath: string) : Result<int64, string> =
    try
        if File.Exists filePath then
            let fileInfo = FileInfo(filePath)
            Ok fileInfo.Length
        else
            Error "File does not exist"
    with ex -> Error $"Error getting file size: {ex.Message}"

/// List directory contents
let listDirectory (basePath: string) (path: string) : Result<string list, string> =
    try
        match validateFilePath basePath path with
        | Error err -> Error err
        | Ok validPath ->
            if Directory.Exists validPath then
                let files = Directory.GetFiles(validPath) |> Array.toList
                let dirs = Directory.GetDirectories(validPath) |> Array.toList
                Ok (dirs @ files)
            else
                Error "Directory does not exist"
    with ex -> Error $"Error listing directory: {ex.Message}"

/// Read file content with size limit
let readFile (basePath: string) (filePath: string) : Result<string, string> =
    try
        match validateFilePath basePath filePath with
        | Error err -> Error err
        | Ok validPath ->
            match getFileSize validPath with
            | Error err -> Error err
            | Ok size ->
                if size > MAX_FILE_SIZE then
                    Error $"File too large ({size} bytes). Maximum allowed: {MAX_FILE_SIZE} bytes"
                else
                    let content = File.ReadAllText(validPath)
                    Ok content
    with ex -> Error $"Error reading file: {ex.Message}"

/// Create empty file
let createEmptyFile (basePath: string) (filePath: string) : Result<unit, string> =
    try
        match validateFilePath basePath filePath with
        | Error err -> Error err
        | Ok validPath ->
            if File.Exists validPath then
                Error "File already exists"
            else
                File.Create(validPath).Dispose()
                Ok ()
    with ex -> Error $"Error creating file: {ex.Message}"

/// Append content to file with size limit
let appendToFile (basePath: string) (filePath: string) (content: string) : Result<unit, string> =
    try
        if int64 content.Length > MAX_CONTENT_SIZE then
            Error $"Content too large ({content.Length} bytes). Maximum allowed: {MAX_CONTENT_SIZE} bytes"
        else
            match validateFilePath basePath filePath with
            | Error err -> Error err
            | Ok validPath ->
                if not (File.Exists validPath) then
                    Error "File does not exist"
                else
                    match getFileSize validPath with
                    | Error err -> Error err
                    | Ok size ->
                        if size + int64 content.Length > MAX_FILE_SIZE then
                            Error $"File would exceed size limit after append"
                        else
                            File.AppendAllText(validPath, content)
                            Ok ()
    with ex -> Error $"Error appending to file: {ex.Message}"

/// Overwrite file content with size limit
let overwriteFile (basePath: string) (filePath: string) (content: string) : Result<unit, string> =
    try
        if int64 content.Length > MAX_CONTENT_SIZE then
            Error $"Content too large ({content.Length} bytes). Maximum allowed: {MAX_CONTENT_SIZE} bytes"
        else
            match validateFilePath basePath filePath with
            | Error err -> Error err
            | Ok validPath ->
                File.WriteAllText(validPath, content)
                Ok ()
    with ex -> Error $"Error overwriting file: {ex.Message}"

/// Create directory
let createDirectory (basePath: string) (dirPath: string) : Result<unit, string> =
    try
        match validateFilePath basePath dirPath with
        | Error err -> Error err
        | Ok validPath ->
            if Directory.Exists validPath then
                Error "Directory already exists"
            else
                Directory.CreateDirectory(validPath) |> ignore
                Ok ()
    with ex -> Error $"Error creating directory: {ex.Message}"

/// Find files by pattern (glob-like)
let findFiles (basePath: string) (pattern: string) : Result<string list, string> =
    try
        if hasPathTraversal pattern then
            Error "Pattern contains path traversal"
        else
            let searchPattern = Path.GetFileName(pattern)
            let searchDir = Path.GetDirectoryName(pattern)
            let searchPath = 
                if String.IsNullOrEmpty searchDir then 
                    basePath 
                else 
                    Path.Combine(basePath, searchDir)
            
            if not (isPathAllowed basePath searchPath) then
                Error "Search path outside allowed directory"
            elif not (Directory.Exists searchPath) then
                Error "Search directory does not exist"
            else
                let files = Directory.GetFiles(searchPath, searchPattern, SearchOption.AllDirectories)
                let validFiles = 
                    files 
                    |> Array.filter (fun f -> isPathAllowed basePath f)
                    |> Array.toList
                Ok validFiles
    with ex -> Error $"Error finding files: {ex.Message}"

/// Get file information
let getFileInfo (basePath: string) (filePath: string) : Result<FileInfo, string> =
    try
        match validateFilePath basePath filePath with
        | Error err -> Error err
        | Ok validPath ->
            if File.Exists validPath then
                Ok (FileInfo(validPath))
            else
                Error "File does not exist"
    with ex -> Error $"Error getting file info: {ex.Message}"

/// Check if file exists
let fileExists (basePath: string) (filePath: string) : Result<bool, string> =
    try
        match validateFilePath basePath filePath with
        | Error err -> Error err
        | Ok validPath ->
            Ok (File.Exists validPath)
    with ex -> Error $"Error checking file existence: {ex.Message}"

/// Check if directory exists
let directoryExists (basePath: string) (dirPath: string) : Result<bool, string> =
    try
        match validateFilePath basePath dirPath with
        | Error err -> Error err
        | Ok validPath ->
            Ok (Directory.Exists validPath)
    with ex -> Error $"Error checking directory existence: {ex.Message}"

/// Move or rename file
let moveFile (basePath: string) (sourcePath: string) (destinationPath: string) : Result<unit, string> =
    try
        // Validate source path
        match validateFilePath basePath sourcePath with
        | Error err -> Error $"Source path error: {err}"
        | Ok validSourcePath ->
            // Validate destination path
            match validateFilePath basePath destinationPath with
            | Error err -> Error $"Destination path error: {err}"
            | Ok validDestPath ->
                // Check if source file exists
                if not (File.Exists validSourcePath) then
                    Error "Source file does not exist"
                // Check if destination already exists
                elif File.Exists validDestPath then
                    Error "Destination file already exists"
                else
                    // Ensure destination directory exists
                    let destDir = Path.GetDirectoryName(validDestPath)
                    if not (String.IsNullOrEmpty destDir) && not (Directory.Exists destDir) then
                        Directory.CreateDirectory(destDir) |> ignore
                    
                    // Move the file
                    File.Move(validSourcePath, validDestPath)
                    Ok ()
    with ex -> Error $"Error moving file: {ex.Message}" 
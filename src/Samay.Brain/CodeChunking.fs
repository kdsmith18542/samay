module Samay.Brain.CodeChunking

open System
open System.Text.RegularExpressions
open System.IO
open Samay.Brain.Types

/// Represents a chunk of code with metadata
type CodeChunk = {
    Content: string
    Type: string // "function", "class", "module", "code"
    StartLine: int
    EndLine: int
    Language: string
}

/// Chunk code by structure (functions, classes, modules)
let chunkCodeByStructure (code: string) (language: string) : CodeChunk list =
    let lines = code.Split('\n')
    let chunks = ResizeArray<CodeChunk>()
    
    // Language-specific patterns
    let patterns = 
        match language.ToLower() with
        | "fsharp" | "fs" ->
            [
                (Regex(@"^\s*(let|let rec|member|static member)\s+(\w+)"), "function")
                (Regex(@"^\s*type\s+(\w+)"), "type")
                (Regex(@"^\s*module\s+(\w+)"), "module")
            ]
        | "csharp" | "cs" ->
            [
                (Regex(@"^\s*(public|private|protected|internal)?\s*(static\s+)?(void|string|int|bool|var)\s+(\w+)"), "method")
                (Regex(@"^\s*(public|private|protected|internal)?\s*class\s+(\w+)"), "class")
                (Regex(@"^\s*namespace\s+(\w+)"), "namespace")
            ]
        | "python" | "py" ->
            [
                (Regex(@"^\s*def\s+(\w+)"), "function")
                (Regex(@"^\s*class\s+(\w+)"), "class")
                (Regex(@"^\s*import\s+(\w+)"), "import")
            ]
        | "javascript" | "js" | "typescript" | "ts" ->
            [
                (Regex(@"^\s*(function|const|let|var)\s+(\w+)"), "function")
                (Regex(@"^\s*class\s+(\w+)"), "class")
                (Regex(@"^\s*import\s+(\w+)"), "import")
            ]
        | _ -> // Default to generic patterns
            [
                (Regex(@"^\s*(function|def|let|const|var)\s+(\w+)"), "function")
                (Regex(@"^\s*class\s+(\w+)"), "class")
                (Regex(@"^\s*module\s+(\w+)"), "module")
            ]
    
    let mutable currentChunk = None
    let mutable startLine = 0
    let mutable currentType = "code"
    
    for i, line in Array.indexed lines do
        let isNewChunk = patterns |> List.exists (fun (pattern, chunkType) ->
            if pattern.IsMatch(line) then
                currentType <- chunkType
                true
            else false)
        
        if isNewChunk then
            // Save previous chunk
            if currentChunk.IsSome then
                chunks.Add({ 
                    Content = String.concat "\n" lines.[startLine..i-1]
                    Type = currentType
                    StartLine = startLine
                    EndLine = i-1
                    Language = language
                })
            
            // Start new chunk
            startLine <- i
            currentChunk <- Some line
    
    // Add final chunk
    if currentChunk.IsSome || lines.Length > 0 then
        chunks.Add({ 
            Content = String.concat "\n" lines.[startLine..]
            Type = currentType
            StartLine = startLine
            EndLine = lines.Length-1
            Language = language
        })
    
    chunks |> List.ofSeq

/// Detect language from file extension or content
let detectLanguage (filePath: string) (content: string) : string =
    let ext = Path.GetExtension(filePath).ToLowerInvariant()
    match ext with
    | ".fs" | ".fsx" -> "fsharp"
    | ".cs" -> "csharp"
    | ".py" -> "python"
    | ".js" -> "javascript"
    | ".ts" -> "typescript"
    | _ ->
        // Fallback to content analysis
        let contentLower = content.ToLowerInvariant()
        if contentLower.Contains("let ") && contentLower.Contains("->") then "fsharp"
        elif contentLower.Contains("def ") && contentLower.Contains(":") then "python"
        elif contentLower.Contains("function ") && contentLower.Contains("=>") then "javascript"
        elif contentLower.Contains("public class") && contentLower.Contains(";") then "csharp"
        else "fsharp" // Default to F#

/// Process large code block for RAG
let processLargeCodeBlock (config: AppConfig) (content: string) (filePath: string option) : CodeChunk list =
    let language = 
        match filePath with
        | Some path -> detectLanguage path content
        | None -> detectLanguage "" content
    
    if content.Length > 2000 then
        // Large file - chunk by structure
        chunkCodeByStructure content language
    else
        // Small file - treat as single chunk
        [{ 
            Content = content
            Type = "code"
            StartLine = 0
            EndLine = content.Split('\n').Length - 1
            Language = language
        }]

/// Create temporary collection name for on-the-fly RAG
let createTemporaryCollectionName () : string =
    let timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
    let guid = Guid.NewGuid().ToString("N")[..8]
    $"temp_rag_{timestamp}_{guid}"

/// Extract user query from prompt (remove code blocks)
let extractUserQuery (prompt: string) : string =
    // Remove code blocks (```...```)
    let codeBlockRegex = Regex(@"```[\s\S]*?```")
    let cleanedPrompt = codeBlockRegex.Replace(prompt, "")
    
    // Remove markdown formatting
    let markdownRegex = Regex(@"\*\*([^*]+)\*\*|`([^`]+)`")
    let finalQuery = markdownRegex.Replace(cleanedPrompt, "$1$2")
    
    finalQuery.Trim()

/// Build focused prompt with relevant code chunks
let buildFocusedPrompt (userQuery: string) (relevantChunks: CodeChunk list) : string =
    let chunksText = 
        relevantChunks
        |> List.mapi (fun i chunk ->
            sprintf "--- Code Chunk %d (%s) ---\n%s" (i+1) chunk.Type chunk.Content)
        |> String.concat "\n\n"
    
    sprintf """You are analyzing code to answer a user's question.

User Question: %s

Relevant Code Chunks:
%s

Please provide a clear, concise answer based on the code above. Focus on the specific question asked."""
        userQuery chunksText 
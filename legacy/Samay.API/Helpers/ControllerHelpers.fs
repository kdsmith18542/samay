namespace Samay.API.Helpers

open System
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Primitives

module ControllerHelpers =
    
    /// Extract user ID from HTTP context (from headers, claims, or session)
    let getUserId (context: HttpContext) : string =
        // Try to get from Authorization header first
        match context.Request.Headers.TryGetValue("Authorization") with
        | true, authHeader when authHeader.Count > 0 ->
            let authValue = authHeader.[0]
            if authValue.StartsWith("Bearer ") then
                // Extract user ID from JWT token (simplified)
                let token = authValue.Substring(7)
                // In a real implementation, you would decode the JWT and extract the user ID
                // For now, we'll use a hash of the token as a user identifier
                let hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))
                Convert.ToBase64String(hash).[..15] // Use first 16 chars
            else
                "anonymous"
        | _ ->
            // Try to get from X-User-ID header
            match context.Request.Headers.TryGetValue("X-User-ID") with
            | true, userIdHeader when userIdHeader.Count > 0 ->
                userIdHeader.[0]
            | _ ->
                // Try to get from session
                match context.Session.TryGetValue("UserId") with
                | true, userIdBytes ->
                    System.Text.Encoding.UTF8.GetString(userIdBytes)
                | false, _ ->
                    // Generate a temporary user ID for anonymous users
                    let tempId = Guid.NewGuid().ToString("N").[..8]
                    context.Session.Set("UserId", System.Text.Encoding.UTF8.GetBytes(tempId))
                    tempId
    
    /// Extract project ID from HTTP context
    let getProjectId (context: HttpContext) : string =
        // Try to get from X-Project-ID header
        match context.Request.Headers.TryGetValue("X-Project-ID") with
        | true, projectIdHeader when projectIdHeader.Count > 0 ->
            projectIdHeader.[0]
        | _ ->
            // Try to get from query string
            match context.Request.Query.TryGetValue("projectId") with
            | true, projectIdQuery when projectIdQuery.Count > 0 ->
                projectIdQuery.[0]
            | _ ->
                // Try to get from session
                match context.Session.TryGetValue("ProjectId") with
                | true, projectIdBytes ->
                    System.Text.Encoding.UTF8.GetString(projectIdBytes)
                | false, _ ->
                    // Default project ID
                    "default"
    
    /// Extract project path from HTTP context
    let getProjectPath (context: HttpContext) : string =
        // Try to get from X-Project-Path header
        match context.Request.Headers.TryGetValue("X-Project-Path") with
        | true, projectPathHeader when projectPathHeader.Count > 0 ->
            projectPathHeader.[0]
        | _ ->
            // Try to get from query string
            match context.Request.Query.TryGetValue("projectPath") with
            | true, projectPathQuery when projectPathQuery.Count > 0 ->
                projectPathQuery.[0]
            | _ ->
                // Try to get from session
                match context.Session.TryGetValue("ProjectPath") with
                | true, projectPathBytes ->
                    System.Text.Encoding.UTF8.GetString(projectPathBytes)
                | false, _ ->
                    // Default to current directory
                    System.IO.Directory.GetCurrentDirectory()
    
    /// Extract or generate session ID from HTTP context
    let getSessionId (context: HttpContext) : string option =
        // Try to get from X-Session-ID header
        match context.Request.Headers.TryGetValue("X-Session-ID") with
        | true, sessionIdHeader when sessionIdHeader.Count > 0 ->
            Some sessionIdHeader.[0]
        | _ ->
            // Try to get from session
            match context.Session.TryGetValue("SessionId") with
            | true, sessionIdBytes ->
                Some (System.Text.Encoding.UTF8.GetString(sessionIdBytes))
            | false, _ ->
                // Generate a new session ID
                let sessionId = Guid.NewGuid().ToString("N").[..12]
                context.Session.Set("SessionId", System.Text.Encoding.UTF8.GetBytes(sessionId))
                Some sessionId
    
    /// Validate and sanitize file path
    let validateFilePath (filePath: string) : Result<string, string> =
        if System.String.IsNullOrWhiteSpace(filePath) then
            Error "File path cannot be empty"
        elif filePath.Contains("..") then
            Error "Path traversal not allowed"
        elif filePath.Length > 260 then
            Error "File path too long"
        else
            Ok filePath
    
    /// Validate and sanitize project path
    let validateProjectPath (projectPath: string) : Result<string, string> =
        if System.String.IsNullOrWhiteSpace(projectPath) then
            Error "Project path cannot be empty"
        elif projectPath.Contains("..") then
            Error "Path traversal not allowed"
        elif projectPath.Length > 260 then
            Error "Project path too long"
        else
            Ok projectPath
    
    /// Create a standardized error response
    let createErrorResponse (error: string) (details: string option) : obj =
        match details with
        | Some detail -> {| error = error; details = detail |} :> obj
        | None -> {| error = error |} :> obj
    
    /// Create a standardized success response
    let createSuccessResponse (message: string) (data: obj option) : obj =
        match data with
        | Some d -> {| message = message; data = d |} :> obj
        | None -> {| message = message |} :> obj 
namespace Samay.Brain

open System
open System.IO
open System.Text.RegularExpressions
open Samay.Brain.Types

module Security =
    
    /// Security configuration settings
    type SecuritySettings = {
        MaxInputLength: int
        AllowedFileExtensions: string list
        BlockedCommands: string list
        MaxFileSize: int64
        AllowedDirectories: string list
        EnableAuditLogging: bool
    }
    
    /// Default security settings for production use
    let defaultSecuritySettings = {
        MaxInputLength = 10000  // 10KB max input
        AllowedFileExtensions = [".fs"; ".cs"; ".ts"; ".js"; ".py"; ".go"; ".rs"; ".cpp"; ".c"; ".h"; ".java"; ".md"; ".txt"; ".json"; ".xml"; ".yaml"; ".yml"]
        BlockedCommands = ["rm"; "del"; "format"; "shutdown"; "reboot"; "passwd"; "sudo"; "chmod"; "chown"; "dd"; "mkfs"]
        MaxFileSize = 1048576L  // 1MB max file size
        AllowedDirectories = ["/home"; "/usr/src"; "/workspace"; "/project"; "/tmp"]
        EnableAuditLogging = true
    }
    
    /// Input validation result
    type ValidationResult = 
        | Valid
        | Invalid of reason: string
    
    /// Security audit event
    type AuditEvent = {
        Timestamp: DateTimeOffset
        UserId: string
        Action: string
        Resource: string
        Success: bool
        Details: string
    }
    
    /// Validates user input for potential security issues
    let validateUserInput (settings: SecuritySettings) (input: string) : ValidationResult =
        // Check input length
        if String.IsNullOrEmpty(input) then
            Invalid "Input cannot be empty"
        elif input.Length > settings.MaxInputLength then
            Invalid $"Input too long. Maximum {settings.MaxInputLength} characters allowed"
        // Check for potential SQL injection patterns - more precise matching with word boundaries
        elif Regex.IsMatch(input, @"\b(xp_|sp_|exec\s|execute\s|declare\s|select\s.*from|insert\s.*into|update\s.*set|delete\s.*from|drop\s.*(table|database)|alter\s.*(table|database))\b", RegexOptions.IgnoreCase) then
            Invalid "Input contains potentially dangerous SQL patterns"
        // Check for command injection patterns
        elif Regex.IsMatch(input, @"(\||;|&|\$\(|\`|<|>|&&|\|\|)", RegexOptions.IgnoreCase) then
            Invalid "Input contains potentially dangerous command injection patterns"
        // Check for path traversal attempts
        elif input.Contains("../") || input.Contains("..\\") then
            Invalid "Path traversal attempts are not allowed"
        // Check for script injection patterns
        elif Regex.IsMatch(input, @"<script|javascript:|vbscript:|onload=|onerror=", RegexOptions.IgnoreCase) then
            Invalid "Input contains potentially dangerous script patterns"
        else
            Valid
    
    /// Validates file path for security
    let validateFilePath (settings: SecuritySettings) (filePath: string) : ValidationResult =
        if String.IsNullOrEmpty(filePath) then
            Invalid "File path cannot be empty"
        else
            try
                let fullPath = Path.GetFullPath(filePath)
                let extension = Path.GetExtension(fullPath).ToLowerInvariant()
                
                // Check file extension
                if not (List.contains extension settings.AllowedFileExtensions) then
                    Invalid $"File extension '{extension}' is not allowed"
                // Check if path is within allowed directories
                elif not (settings.AllowedDirectories |> List.exists (fun dir -> fullPath.StartsWith(dir, StringComparison.OrdinalIgnoreCase))) then
                    Invalid $"File path '{fullPath}' is outside allowed directories"
                // Check for path traversal
                elif fullPath.Contains("../") || fullPath.Contains("..\\") then
                    Invalid "Path traversal is not allowed"
                else
                    Valid
            with
            | ex -> Invalid $"Invalid file path: {ex.Message}"
    
    /// Validates command for execution safety
    let validateCommand (settings: SecuritySettings) (command: string) : ValidationResult =
        if String.IsNullOrEmpty(command) then
            Invalid "Command cannot be empty"
        else
            let commandLower = command.ToLowerInvariant()
            let commandParts = commandLower.Split([|' '; '\t'|], StringSplitOptions.RemoveEmptyEntries)
            
            // Check for blocked commands
            match commandParts with
            | [||] -> Invalid "Command cannot be empty"
            | parts when parts |> Array.exists (fun part -> List.contains part settings.BlockedCommands) ->
                Invalid "Command contains blocked operations"
            // Check for dangerous patterns
            | _ when commandLower.Contains("rm -rf") || commandLower.Contains("del /") ->
                Invalid "Destructive file operations are not allowed"
            | _ when commandLower.Contains("sudo") || commandLower.Contains("su ") ->
                Invalid "Privilege escalation is not allowed"
            | _ when commandLower.Contains("curl") && (commandLower.Contains("http://") || commandLower.Contains("https://")) ->
                Invalid "Network operations are restricted"
            | _ when Regex.IsMatch(commandLower, @"(&&|\|\||;|\|)", RegexOptions.IgnoreCase) ->
                Invalid "Command chaining is not allowed"
            | _ -> Valid
    
    /// Sanitizes user input by removing potentially dangerous characters
    let sanitizeInput (input: string) : string =
        if String.IsNullOrEmpty(input) then
            ""
        else
            // Remove null bytes and control characters
            let sanitized = Regex.Replace(input, @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]", "")
            // Remove potential script injection patterns
            let sanitized2 = Regex.Replace(sanitized, @"<script[^>]*>.*?</script>", "", RegexOptions.IgnoreCase)
            // Limit length
            if sanitized2.Length > 10000 then
                sanitized2.Substring(0, 10000)
            else
                sanitized2
    
    /// Checks if file size is within limits
    let validateFileSize (settings: SecuritySettings) (filePath: string) : ValidationResult =
        try
            if File.Exists(filePath) then
                let fileInfo = FileInfo(filePath)
                if fileInfo.Length > settings.MaxFileSize then
                    Invalid $"File size ({fileInfo.Length} bytes) exceeds maximum allowed size ({settings.MaxFileSize} bytes)"
                else
                    Valid
            else
                Invalid "File does not exist"
        with
        | ex -> Invalid $"Error checking file size: {ex.Message}"
    
    /// Logs security audit events
    let logAuditEvent (logger: ILogger) (settings: SecuritySettings) (event: AuditEvent) : unit =
        if settings.EnableAuditLogging then
            let timestamp = event.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")
            let logMessage = $"[AUDIT] {timestamp} | User: {event.UserId} | Action: {event.Action} | Resource: {event.Resource} | Success: {event.Success} | Details: {event.Details}"
            logger.LogInformation(logMessage)
    
    /// Creates an audit event
    let createAuditEvent (userId: string) (action: string) (resource: string) (success: bool) (details: string) : AuditEvent =
        {
            Timestamp = DateTimeOffset.UtcNow
            UserId = userId
            Action = action
            Resource = resource
            Success = success
            Details = details
        }
    
    /// Comprehensive validation for user requests
    let validateUserRequest (settings: SecuritySettings) (logger: ILogger) (userId: string) (action: string) (input: string) (filePath: string option) : ValidationResult =
        // Validate input
        match validateUserInput settings input with
        | Invalid reason ->
            let event = createAuditEvent userId action (filePath |> Option.defaultValue "none") false $"Input validation failed: {reason}"
            logAuditEvent logger settings event
            Invalid reason
        | Valid ->
            // Validate file path if provided
            match filePath with
            | Some path ->
                match validateFilePath settings path with
                | Invalid reason ->
                    let event = createAuditEvent userId action path false $"File path validation failed: {reason}"
                    logAuditEvent logger settings event
                    Invalid reason
                | Valid ->
                    match validateFileSize settings path with
                    | Invalid reason ->
                        let event = createAuditEvent userId action path false $"File size validation failed: {reason}"
                        logAuditEvent logger settings event
                        Invalid reason
                    | Valid ->
                        let event = createAuditEvent userId action path true "Request validated successfully"
                        logAuditEvent logger settings event
                        Valid
            | None ->
                let event = createAuditEvent userId action "none" true "Request validated successfully"
                logAuditEvent logger settings event
                Valid
    
    /// Rate limiting functionality
    type RateLimiter = {
        mutable RequestCounts: Map<string, (DateTimeOffset * int)>
        MaxRequestsPerMinute: int
        CleanupIntervalMinutes: int
    }
    
    /// Creates a new rate limiter
    let createRateLimiter (maxRequestsPerMinute: int) : RateLimiter =
        {
            RequestCounts = Map.empty
            MaxRequestsPerMinute = maxRequestsPerMinute
            CleanupIntervalMinutes = 5
        }
    
    /// Checks if a user has exceeded rate limits
    let checkRateLimit (rateLimiter: RateLimiter) (userId: string) : ValidationResult =
        let now = DateTimeOffset.UtcNow
        let cutoff = now.AddMinutes(-1.0)
        
        // Clean up old entries
        rateLimiter.RequestCounts <- 
            rateLimiter.RequestCounts 
            |> Map.filter (fun _ (timestamp, _) -> timestamp > cutoff)
        
        // Check current count
        match Map.tryFind userId rateLimiter.RequestCounts with
        | Some (timestamp, count) when timestamp > cutoff ->
            if count >= rateLimiter.MaxRequestsPerMinute then
                Invalid $"Rate limit exceeded. Maximum {rateLimiter.MaxRequestsPerMinute} requests per minute"
            else
                rateLimiter.RequestCounts <- Map.add userId (now, count + 1) rateLimiter.RequestCounts
                Valid
        | _ ->
            rateLimiter.RequestCounts <- Map.add userId (now, 1) rateLimiter.RequestCounts
            Valid 
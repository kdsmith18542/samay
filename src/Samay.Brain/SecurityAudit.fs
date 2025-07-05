namespace Samay.Brain

open System
open System.IO
open System.Text.RegularExpressions
open System.Collections.Generic
open Microsoft.Extensions.Logging

/// Security vulnerability types
type VulnerabilityType =
    | PathTraversal
    | CommandInjection
    | SqlInjection
    | XssInjection
    | FileUpload
    | HardcodedCredentials
    | WeakEncryption
    | MissingValidation
    | InsecureDeserialization
    | InformationDisclosure
    | PrivilegeEscalation
    | DenialOfService

/// Security vulnerability severity
type VulnerabilitySeverity =
    | Critical
    | High
    | Medium
    | Low
    | Info

/// Security vulnerability information
type Vulnerability = {
    Type: VulnerabilityType
    Severity: VulnerabilitySeverity
    FilePath: string
    LineNumber: int
    Code: string
    Description: string
    Recommendation: string
    CweId: string option
}

/// Security audit configuration
type SecurityAuditConfig = {
    ScanDirectories: string list
    ExcludePatterns: string list
    FileExtensions: string list
    MaxFileSize: int64
    EnableDeepScan: bool
    GenerateReport: bool
    ReportPath: string option
}

/// Security audit result
type SecurityAuditResult = {
    Vulnerabilities: Vulnerability list
    ScanSummary: {
        FilesScanned: int
        LinesScanned: int
        VulnerabilitiesFound: int
        ScanDuration: TimeSpan
    }
    Recommendations: string list
    RiskScore: float
}

/// Security patterns for detection
module SecurityPatterns =
    
    /// Path traversal patterns
    let pathTraversalPatterns = [
        @"\.\./"
        @"\.\.\\"
        @"%2e%2e%2f"
        @"%2e%2e%5c"
        @"\.\.%2f"
        @"\.\.%5c"
    ]
    
    /// Command injection patterns
    let commandInjectionPatterns = [
        @"\b(exec|system|eval|shell_exec|passthru|popen|proc_open|pcntl_exec)\s*\("
        @"\b(rm|del|format|shutdown|reboot|sudo|su|chmod|chown)\s+"
        @"[;&|`$()]"
        @"\b(wget|curl|nc|netcat|telnet)\s+"
    ]
    
    /// SQL injection patterns
    let sqlInjectionPatterns = [
        @"\b(select|insert|update|delete|drop|alter|create|exec|execute)\s+.*\b(from|into|set|where)\b"
        @"'.*'"
        @""".*"""
        @"\b(union|or|and)\s+.*\b(select|insert|update|delete)\b"
    ]
    
    /// XSS injection patterns
    let xssInjectionPatterns = [
        @"<script[^>]*>"
        @"javascript:"
        @"vbscript:"
        @"onload\s*="
        @"onerror\s*="
        @"onclick\s*="
        @"onmouseover\s*="
    ]
    
    /// Hardcoded credential patterns
    let hardcodedCredentialPatterns = [
        @"password\s*=\s*['""][^'""]+['""]"
        @"secret\s*=\s*['""][^'""]+['""]"
        @"api_key\s*=\s*['""][^'""]+['""]"
        @"token\s*=\s*['""][^'""]+['""]"
        @"key\s*=\s*['""][^'""]+['""]"
    ]
    
    /// Weak encryption patterns
    let weakEncryptionPatterns = [
        @"\bmd5\s*\("
        @"\bsha1\s*\("
        @"\bdes\b"
        @"\b3des\b"
        @"\bmd4\b"
    ]
    
    /// Insecure deserialization patterns
    let insecureDeserializationPatterns = [
        @"\b(unserialize|pickle\.loads|yaml\.load|json\.loads)\s*\("
        @"\b(DataContractSerializer|BinaryFormatter|XmlSerializer)\b"
    ]

/// Security audit scanner
type SecurityAuditScanner(logger: ILogger) =
    
    let mutable vulnerabilities = List<Vulnerability>()
    let mutable filesScanned = 0
    let mutable linesScanned = 0
    let scanStartTime = DateTime.UtcNow
    
    /// Check if file should be scanned
    let shouldScanFile (filePath: string) (config: SecurityAuditConfig) : bool =
        let fileName = Path.GetFileName(filePath)
        let extension = Path.GetExtension(filePath).ToLowerInvariant()
        
        // Check file size
        let fileInfo = FileInfo(filePath)
        if fileInfo.Length > config.MaxFileSize then
            false
        // Check if file extension is included
        elif not (List.contains extension config.FileExtensions) then
            false
        // Check exclude patterns
        elif config.ExcludePatterns |> List.exists (fun pattern -> 
            Regex.IsMatch(filePath, pattern, RegexOptions.IgnoreCase)) then
            false
        else
            true
    
    /// Scan file for vulnerabilities
    let scanFile (filePath: string) (config: SecurityAuditConfig) : unit =
        try
            if not (shouldScanFile filePath config) then
                ()
            else
                let lines = File.ReadAllLines(filePath)
                linesScanned <- linesScanned + lines.Length
                
                for lineIndex, line in Array.indexed lines do
                    let lineNumber = lineIndex + 1
                    let lineLower = line.ToLowerInvariant()
                    
                    // Check for path traversal
                    SecurityPatterns.pathTraversalPatterns
                    |> List.iter (fun pattern ->
                        if Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase) then
                            let vulnerability = {
                                Type = PathTraversal
                                Severity = High
                                FilePath = filePath
                                LineNumber = lineNumber
                                Code = line.Trim()
                                Description = "Potential path traversal vulnerability detected"
                                Recommendation = "Use Path.GetFullPath() and validate against allowed directories"
                                CweId = Some "CWE-22"
                            }
                            vulnerabilities.Add(vulnerability)
                    )
                    
                    // Check for command injection
                    SecurityPatterns.commandInjectionPatterns
                    |> List.iter (fun pattern ->
                        if Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase) then
                            let vulnerability = {
                                Type = CommandInjection
                                Severity = Critical
                                FilePath = filePath
                                LineNumber = lineNumber
                                Code = line.Trim()
                                Description = "Potential command injection vulnerability detected"
                                Recommendation = "Use parameterized commands and validate all inputs"
                                CweId = Some "CWE-78"
                            }
                            vulnerabilities.Add(vulnerability)
                    )
                    
                    // Check for SQL injection
                    SecurityPatterns.sqlInjectionPatterns
                    |> List.iter (fun pattern ->
                        if Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase) then
                            let vulnerability = {
                                Type = SqlInjection
                                Severity = Critical
                                FilePath = filePath
                                LineNumber = lineNumber
                                Code = line.Trim()
                                Description = "Potential SQL injection vulnerability detected"
                                Recommendation = "Use parameterized queries and input validation"
                                CweId = Some "CWE-89"
                            }
                            vulnerabilities.Add(vulnerability)
                    )
                    
                    // Check for XSS injection
                    SecurityPatterns.xssInjectionPatterns
                    |> List.iter (fun pattern ->
                        if Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase) then
                            let vulnerability = {
                                Type = XssInjection
                                Severity = High
                                FilePath = filePath
                                LineNumber = lineNumber
                                Code = line.Trim()
                                Description = "Potential XSS vulnerability detected"
                                Recommendation = "Use HTML encoding and content security policies"
                                CweId = Some "CWE-79"
                            }
                            vulnerabilities.Add(vulnerability)
                    )
                    
                    // Check for hardcoded credentials
                    SecurityPatterns.hardcodedCredentialPatterns
                    |> List.iter (fun pattern ->
                        if Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase) then
                            let vulnerability = {
                                Type = HardcodedCredentials
                                Severity = High
                                FilePath = filePath
                                LineNumber = lineNumber
                                Code = line.Trim()
                                Description = "Hardcoded credentials detected"
                                Recommendation = "Use environment variables or secure configuration management"
                                CweId = Some "CWE-259"
                            }
                            vulnerabilities.Add(vulnerability)
                    )
                    
                    // Check for weak encryption
                    SecurityPatterns.weakEncryptionPatterns
                    |> List.iter (fun pattern ->
                        if Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase) then
                            let vulnerability = {
                                Type = WeakEncryption
                                Severity = Medium
                                FilePath = filePath
                                LineNumber = lineNumber
                                Code = line.Trim()
                                Description = "Weak encryption algorithm detected"
                                Recommendation = "Use strong encryption algorithms (AES-256, SHA-256, etc.)"
                                CweId = Some "CWE-327"
                            }
                            vulnerabilities.Add(vulnerability)
                    )
                    
                    // Check for insecure deserialization
                    SecurityPatterns.insecureDeserializationPatterns
                    |> List.iter (fun pattern ->
                        if Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase) then
                            let vulnerability = {
                                Type = InsecureDeserialization
                                Severity = High
                                FilePath = filePath
                                LineNumber = lineNumber
                                Code = line.Trim()
                                Description = "Insecure deserialization detected"
                                Recommendation = "Use secure deserialization methods and validate input"
                                CweId = Some "CWE-502"
                            }
                            vulnerabilities.Add(vulnerability)
                    )
                
                filesScanned <- filesScanned + 1
                
        with
        | ex ->
            logger.LogWarning("Error scanning file {FilePath}: {Error}", filePath, ex.Message)
    
    /// Recursively scan directory
    let rec scanDirectory (directory: string) (config: SecurityAuditConfig) : unit =
        try
            if Directory.Exists(directory) then
                // Scan files in current directory
                Directory.GetFiles(directory)
                |> Array.iter (fun file -> scanFile file config)
                
                // Recursively scan subdirectories
                if config.EnableDeepScan then
                    Directory.GetDirectories(directory)
                    |> Array.iter (fun subdir -> scanDirectory subdir config)
                    
        with
        | ex ->
            logger.LogWarning("Error scanning directory {Directory}: {Error}", directory, ex.Message)
    
    /// Calculate risk score based on vulnerabilities
    let calculateRiskScore (vulnerabilities: Vulnerability list) : float =
        let severityScores = Map.ofList [
            Critical, 10.0
            High, 7.0
            Medium, 4.0
            Low, 2.0
            Info, 1.0
        ]
        
        let totalScore = 
            vulnerabilities
            |> List.sumBy (fun v -> Map.find v.Severity severityScores)
        
        let maxPossibleScore = float vulnerabilities.Length * 10.0
        
        if maxPossibleScore > 0.0 then
            (totalScore / maxPossibleScore) * 100.0
        else
            0.0
    
    /// Generate recommendations based on vulnerabilities
    let generateRecommendations (vulnerabilities: Vulnerability list) : string list =
        let recommendations = List<string>()
        
        let criticalCount = vulnerabilities |> List.filter (fun v -> v.Severity = Critical) |> List.length
        let highCount = vulnerabilities |> List.filter (fun v -> v.Severity = High) |> List.length
        let mediumCount = vulnerabilities |> List.filter (fun v -> v.Severity = Medium) |> List.length
        
        if criticalCount > 0 then
            recommendations.Add($"Immediate action required: {criticalCount} critical vulnerabilities found")
        
        if highCount > 0 then
            recommendations.Add($"High priority: Address {highCount} high-severity vulnerabilities")
        
        if mediumCount > 0 then
            recommendations.Add($"Medium priority: Review {mediumCount} medium-severity vulnerabilities")
        
        // Add specific recommendations based on vulnerability types
        let vulnerabilityTypes = vulnerabilities |> List.map (fun v -> v.Type) |> List.distinct
        
        if List.contains PathTraversal vulnerabilityTypes then
            recommendations.Add("Implement strict path validation and use Path.GetFullPath()")
        
        if List.contains CommandInjection vulnerabilityTypes then
            recommendations.Add("Use parameterized commands and implement command allowlisting")
        
        if List.contains SqlInjection vulnerabilityTypes then
            recommendations.Add("Use parameterized queries and implement input validation")
        
        if List.contains HardcodedCredentials vulnerabilityTypes then
            recommendations.Add("Move credentials to environment variables or secure configuration")
        
        recommendations |> List.ofSeq
    
    /// Generate security audit report
    let generateReport (result: SecurityAuditResult) (reportPath: string) : unit =
        try
            let reportContent = [
                "# Security Audit Report"
                ""
                $"**Generated:** {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss UTC}"
                $"**Scan Duration:** {result.ScanSummary.ScanDuration}"
                $"**Files Scanned:** {result.ScanSummary.FilesScanned}"
                $"**Lines Scanned:** {result.ScanSummary.LinesScanned}"
                $"**Vulnerabilities Found:** {result.ScanSummary.VulnerabilitiesFound}"
                $"**Risk Score:** {result.RiskScore:F1}%"
                ""
                "## Executive Summary"
                ""
                if result.Vulnerabilities.IsEmpty then
                    "✅ No security vulnerabilities detected during the scan."
                else
                    $"⚠️ **{result.Vulnerabilities.Length} security vulnerabilities found**"
                ""
                "## Recommendations"
                ""
                result.Recommendations
                |> List.map (fun rec -> $"* {rec}")
                |> String.concat "\n"
                ""
                "## Detailed Findings"
                ""
            ]
            
            let vulnerabilityDetails = 
                result.Vulnerabilities
                |> List.groupBy (fun v -> v.Severity)
                |> List.sortBy (fun (severity, _) -> 
                    match severity with
                    | Critical -> 0 | High -> 1 | Medium -> 2 | Low -> 3 | Info -> 4)
                |> List.collect (fun (severity, vulns) ->
                    [
                        $"### {severity} Severity Vulnerabilities"
                        ""
                        vulns
                        |> List.map (fun v ->
                            [
                                $"**File:** {v.FilePath}:{v.LineNumber}"
                                $"**Type:** {v.Type}"
                                $"**CWE:** {v.CweId |> Option.defaultValue "N/A"}"
                                $"**Description:** {v.Description}"
                                $"**Recommendation:** {v.Recommendation}"
                                $"**Code:** `{v.Code}`"
                                ""
                            ] |> String.concat "\n"
                        )
                        |> String.concat "\n"
                        ""
                    ]
                )
            
            let fullReport = reportContent @ vulnerabilityDetails |> String.concat "\n"
            File.WriteAllText(reportPath, fullReport)
            
            logger.LogInformation("Security audit report generated: {ReportPath}", reportPath)
            
        with
        | ex ->
            logger.LogError(ex, "Error generating security audit report")
    
    /// Run security audit
    member this.RunAudit (config: SecurityAuditConfig) : SecurityAuditResult =
        logger.LogInformation("Starting security audit scan...")
        
        // Reset counters
        vulnerabilities.Clear()
        filesScanned <- 0
        linesScanned <- 0
        
        // Scan all configured directories
        config.ScanDirectories
        |> List.iter (fun directory -> scanDirectory directory config)
        
        let scanDuration = DateTime.UtcNow - scanStartTime
        let vulnerabilitiesList = vulnerabilities |> List.ofSeq
        let riskScore = calculateRiskScore vulnerabilitiesList
        let recommendations = generateRecommendations vulnerabilitiesList
        
        let result = {
            Vulnerabilities = vulnerabilitiesList
            ScanSummary = {
                FilesScanned = filesScanned
                LinesScanned = linesScanned
                VulnerabilitiesFound = vulnerabilitiesList.Length
                ScanDuration = scanDuration
            }
            Recommendations = recommendations
            RiskScore = riskScore
        }
        
        // Generate report if requested
        match config.GenerateReport, config.ReportPath with
        | true, Some reportPath ->
            generateReport result reportPath
        | _ -> ()
        
        logger.LogInformation("Security audit completed: {VulnerabilitiesFound} vulnerabilities found, Risk Score: {RiskScore:F1}%", 
            result.ScanSummary.VulnerabilitiesFound, result.RiskScore)
        
        result

/// Default security audit configuration
module SecurityAuditConfig =
    
    let defaultConfig = {
        ScanDirectories = ["src"; "tests"]
        ExcludePatterns = [
            @"\.git"
            @"\.vs"
            @"bin"
            @"obj"
            @"node_modules"
            @"\.nuget"
            @"\.vscode"
        ]
        FileExtensions = [".fs"; ".cs"; ".ts"; ".js"; ".py"; ".go"; ".rs"; ".cpp"; ".c"; ".h"; ".java"]
        MaxFileSize = 1024L * 1024L // 1MB
        EnableDeepScan = true
        GenerateReport = true
        ReportPath = Some "security-audit-report.md"
    } 
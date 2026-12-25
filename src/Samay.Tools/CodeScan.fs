namespace Samay.Tools

open System
open System.IO
open System.Text.RegularExpressions

/// A static-analysis finding produced by the built-in scanner.
type ScanFinding = {
    Line: int
    Column: int
    Type: string        // "error" | "warning" | "info"
    Severity: string    // "high" | "medium" | "low"
    Message: string
    Suggestion: string
}

/// Lightweight, deterministic static scan of a workspace file (no LLM required).
module CodeScan =

    type private Rule = {
        Pattern: Regex
        Type: string
        Severity: string
        Message: string
        Suggestion: string
    }

    let private rule pattern typ severity message suggestion =
        { Pattern = Regex(pattern, RegexOptions.Compiled); Type = typ; Severity = severity; Message = message; Suggestion = suggestion }

    let private rules = [
        rule @"\bFIXME\b" "warning" "medium" "FIXME comment found" "Resolve the FIXME before shipping."
        rule @"\bTODO\b" "info" "low" "TODO comment found" "Resolve or track this TODO."
        rule @"\bdebugger\b" "warning" "medium" "Debugger statement found" "Remove the debugger statement."
        rule @"\beval\s*\(" "error" "high" "Use of eval() detected" "Avoid eval(); use a safe parser or explicit logic."
        rule @"dangerouslySetInnerHTML" "error" "high" "dangerouslySetInnerHTML detected" "Sanitize input or render as text instead."
        rule @"\bconsole\.log\s*\(" "warning" "low" "console.log call found" "Remove debug logging or use a logger."
        rule @"\bprintStackTrace\s*\(" "warning" "low" "printStackTrace call found" "Use structured error handling or logging."
    ]

    /// Scan a file inside the workspace root. Returns Error for invalid paths or paths outside the root.
    let scanFile (workingDirectory: string) (filePath: string) : Result<ScanFinding list, string> =
        match Policy.resolvePath workingDirectory filePath with
        | Error e -> Error e
        | Ok full ->
            if not (File.Exists full) then Error (sprintf "File not found: %s" filePath)
            else
                try
                    let info = FileInfo(full)
                    if info.Length > 1048576L then Ok []
                    else
                        let text = File.ReadAllText full
                        if text.Contains('\000') then Ok []
                        else
                            let lines = text.Split('\n')
                            let findings = ResizeArray<ScanFinding>()
                            for lineIdx in 0 .. lines.Length - 1 do
                                let line = lines.[lineIdx]
                                for r in rules do
                                    let m = r.Pattern.Match line
                                    if m.Success then
                                        findings.Add {
                                            Line = lineIdx + 1
                                            Column = m.Index + 1
                                            Type = r.Type
                                            Severity = r.Severity
                                            Message = r.Message
                                            Suggestion = r.Suggestion
                                        }
                            Ok (findings |> Seq.sortBy (fun f -> f.Line, f.Column) |> List.ofSeq)
                with ex -> Error (sprintf "Failed to scan %s: %s" filePath ex.Message)

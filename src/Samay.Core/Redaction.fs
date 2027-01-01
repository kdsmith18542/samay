namespace Samay.Core

open System
open System.Text.RegularExpressions

/// Best-effort removal of secrets before text is stored.
/// Existing text that is not recognised as a secret is left unchanged.
module SecretRedaction =

    let private options = RegexOptions.Compiled ||| RegexOptions.IgnoreCase

    let private rx (pattern: string) = Regex(pattern, options)

    let private privateKeyBlock =
        rx @"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|\z)"

    let private stringPatterns =
        [
            rx @"\b(?:sk|rk)-(?:ant-)?[A-Za-z0-9_-]{16,}\b", "[REDACTED]"
            rx @"\b(?:sk|rk)_(?:live|test)_[A-Za-z0-9]{10,}\b", "[REDACTED]"
            rx @"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}\b", "[REDACTED]"
            rx @"\bgithub_pat_[A-Za-z0-9_]{20,}\b", "[REDACTED]"
            rx @"\bglpat-[A-Za-z0-9_-]{16,}\b", "[REDACTED]"
            rx @"\bxox[baprs]-[A-Za-z0-9-]{10,}\b", "[REDACTED]"
            rx @"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", "[REDACTED]"
            rx @"\bAIza[0-9A-Za-z_-]{35}\b", "[REDACTED]"
            rx @"\b(?:npm|pypi)_[A-Za-z0-9_-]{16,}\b", "[REDACTED]"
            rx @"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", "[REDACTED]"
        ]

    let private bearerToken =
        rx @"(?<kind>\b(?:Bearer|Basic))\s+[A-Za-z0-9._~+/=-]{8,}"

    let private authHeader =
        rx @"(?<prefix>\b(?:authorization|proxy-authorization)\s*[:=]\s*)(?<value>[^\r\n""']+)"

    let private urlCredentials =
        rx @"(?<prefix>[A-Za-z][A-Za-z0-9+.-]*://[^/\s:@""'`]+:)(?<password>[^@\s/""'`]+)(?<suffix>@)"

    // Keys that commonly hold credentials, including names such as OPENAI_API_KEY or GITHUB_TOKEN.
    let private secretKeyTerm =
        "(?:api[_-]?key|apikey|access[_-]?key|secret[_-]?key|private[_-]?key|client[_-]?secret|account[_-]?key|password|passwd|pwd|token|secret|credential|auth[_-]?token|auth[_-]?key)"

    let private secretKey =
        "(?<![A-Za-z0-9])[\"']?(?:[A-Za-z0-9]+[_.-])*" + secretKeyTerm + "(?![A-Za-z0-9])[\"']?"

    let private quotedKeyValue =
        rx ("(?<prefix>" + secretKey + @"\s*(?:=|:|=>)\s*)(?<quote>[""'])(?<value>[^""'\r\n]*?)\k<quote>")

    let private unquotedKeyValue =
        rx ("(?<prefix>" + secretKey + @"\s*(?:=|:|=>)\s*)(?<value>[^\s""',;&]+)")

    let private redactQuotedValue (m: Match) =
        if m.Groups.["value"].Value.Length = 0 then m.Value
        else
            let quote = m.Groups.["quote"].Value
            m.Groups.["prefix"].Value + quote + "[REDACTED]" + quote

    /// Remove common secret shapes and credential assignments from text.
    let redact (text: string) : string =
        if String.IsNullOrEmpty text then text
        else
            let mutable result = privateKeyBlock.Replace(text, "[REDACTED PRIVATE KEY]")
            for pattern, replacement in stringPatterns do
                result <- pattern.Replace(result, replacement)
            result <- bearerToken.Replace(result, fun m -> m.Groups.["kind"].Value + " [REDACTED]")
            result <- authHeader.Replace(result, fun m -> m.Groups.["prefix"].Value + "[REDACTED]")
            result <-
                urlCredentials.Replace(
                    result,
                    fun m -> m.Groups.["prefix"].Value + "[REDACTED]" + m.Groups.["suffix"].Value)
            result <- quotedKeyValue.Replace(result, MatchEvaluator(redactQuotedValue))
            result <- unquotedKeyValue.Replace(result, fun m -> m.Groups.["prefix"].Value + "[REDACTED]")
            result

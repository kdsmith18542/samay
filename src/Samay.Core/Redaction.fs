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
            rx @"\bpypi-[A-Za-z0-9_-]{16,}\b", "[REDACTED]"
            rx @"\b(?:hf|gsk)_[A-Za-z0-9]{20,}\b", "[REDACTED]"
            rx @"\bSG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}", "[REDACTED]"
            rx @"(?<=\bhooks\.slack\.com/(?:services|workflows|triggers)/)[A-Za-z0-9_/-]+", "[REDACTED]"
            rx @"(?<=\bdiscord(?:app)?\.com/api/webhooks/)[A-Za-z0-9_/-]+", "[REDACTED]"
        ]

    let private bearerToken =
        rx @"(?<prefix>\b(?:Bearer|Basic)\s+)[A-Za-z0-9._~+/=-]{8,}"

    let private headerValue =
        rx @"(?<prefix>\b(?:(?:proxy-)?authorization\s*[:=]|(?:set-)?cookie\s*:)\s*)[^\r\n""']+"

    // The user name may be empty, as in redis://:password@host. The password ends at the last @ before the path.
    let private urlPassword =
        rx @"(?<prefix>[A-Za-z][A-Za-z0-9+.-]*://[^/\s:@""'`]*:)[^\s/""'`]+(?=@)"

    // A token in place of the user name, as in https://TOKEN@host.
    let private urlToken =
        rx @"(?<prefix>[A-Za-z][A-Za-z0-9+.-]*://)[A-Za-z0-9_-]{20,}(?=@)"

    // Keys that commonly hold credentials, including names such as OPENAI_API_KEY or GITHUB_TOKEN.
    let private secretKeyTerm =
        "(?:api[_-]?key|apikey|access[_-]?key|secret[_-]?key|private[_-]?key|client[_-]?secret|account[_-]?key|password|passwd|passphrase|pwd|token|secret|credential|auth[_-]?token|auth[_-]?key)"

    // Names written as one word, such as PGPASSWORD or dbPassword.
    let private joinedKeyTerm = "(?:api[_-]?key|password|passwd|passphrase|secret)"

    let private secretKey =
        "(?:(?<![A-Za-z0-9])(?:[A-Za-z0-9]+[_.-])*" + secretKeyTerm
        + "|(?<![A-Za-z0-9_.-])[A-Za-z0-9_.-]{1,64}" + joinedKeyTerm + ")(?![A-Za-z0-9])"

    let private assign = @"\s*(?:=>|=|:)\s*"

    // Quotes escaped inside another string, as in {\"password\":\"value\"}.
    let private escapedKeyValue =
        rx ("(?<prefix>" + secretKey + @"(?:\\+[""'])?" + assign + @"(?<quote>\\+[""']))[^\r\n]*?(?=\k<quote>)")

    let private quotedKeyValue =
        rx ("(?<prefix>" + secretKey + @"[""']?" + assign + @"(?<quote>[""']))(?:\\.|(?!\k<quote>)[^\\\r\n])+(?=\k<quote>)")

    // A value whose closing quote is missing, for example because the text was cut.
    let private unclosedKeyValue =
        rx ("(?<prefix>" + secretKey + @"[""']?" + assign + @"(?<quote>[""']))(?!\k<quote>)(?:(?!\k<quote>)[^\r\n])+(?=[\r\n]|\z)")

    let private unquotedKeyValue =
        rx ("(?<prefix>" + secretKey + @"[""']?" + assign + @")[^\s""',;&\\]+")

    // camelCase names such as accessToken, only when the value has a digit, so that code such as
    // "cancellationToken: CancellationToken" stays readable.
    let private joinedToken =
        rx @"(?<prefix>\b[A-Za-z0-9]{1,64}(?-i:Token)[""']?\s*(?:=|:)\s*[""']?)(?=[A-Za-z_./+=-]*[0-9])[A-Za-z0-9_./+=-]{12,}"

    // Variables such as DB_PASS and REDIS_AUTH. Switches such as NO_AUTH=true are left alone.
    let private passVariable =
        rx @"(?<prefix>(?<![A-Za-z0-9])(?:(?-i:[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)*_(?:PASS|AUTH))|(?:db|user|smtp|mysql|postgres|redis|admin|root)_pass)=)(?!(?:true|false|yes|no|on|off|none|[0-9])(?![^\s;&]))(?:""[^""\r\n]*""?|'[^'\r\n]*'?|[^\s""';&]+)"

    // One command-line value, quoted or not.
    let private argument = @"(?:""[^""\r\n]*""?|'[^'\r\n]*'?|[^\s""';|&]+)"

    let private secretOption =
        rx (@"(?<prefix>(?<![A-Za-z0-9-])--(?:[a-z0-9]+-)*(?:password|passwd|pass|passphrase|token|secret|api-?key|access-key|secret-key)[ \t]+)(?!-)" + argument)

    // Short options that hold a password only for these commands.
    let private commandPassword =
        let sameCommand = @"\b[^\r\n|;&]{0,500}?"
        [
            @"\b(?:mysql(?:dump|admin|import|check|show|sh)?|mariadb(?:-dump|-admin)?)" + sameCommand + @"\s(?-i:-p)(?=\S)"
            @"\bsshpass" + sameCommand + @"\s(?-i:-p)\s*"
            @"\b(?:docker|podman|nerdctl|buildah|helm|oc|az)" + sameCommand + @"\blogin" + sameCommand + @"\s(?-i:-p)[ \t=]*"
            @"\bredis-cli" + sameCommand + @"\s(?-i:-a)\s+"
        ]
        |> List.map (fun prefix -> rx ("(?<prefix>" + prefix + ")" + argument))

    // curl -u user:password, keeping the user name.
    let private curlUser =
        rx @"(?<prefix>\bcurl\b[^\r\n|;&]{0,500}?\s(?:(?-i:-u|-U)|--user|--proxy-user)[ \t=]*(?<quote>[""'])?[^\s:""']*:)(?(quote)(?:(?!\k<quote>)[^\r\n])+|[^\s""']+)"

    /// Patterns that keep everything up to the secret, in the order they are applied.
    let private prefixedPatterns =
        [ bearerToken; headerValue; urlPassword; urlToken ]
        @ commandPassword
        @ [ curlUser; secretOption; escapedKeyValue; quotedKeyValue; unclosedKeyValue; unquotedKeyValue; joinedToken; passVariable ]

    let private keepPrefix = MatchEvaluator(fun m -> m.Groups.["prefix"].Value + "[REDACTED]")

    /// Remove common secret shapes and credential assignments from text.
    let redact (text: string) : string =
        if String.IsNullOrEmpty text then text
        else
            let mutable result = privateKeyBlock.Replace(text, "[REDACTED PRIVATE KEY]")
            for pattern, replacement in stringPatterns do
                result <- pattern.Replace(result, replacement)
            for pattern in prefixedPatterns do
                result <- pattern.Replace(result, keepPrefix)
            result

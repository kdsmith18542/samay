namespace Samay.Brain

/// Supported programming languages for Samay Brain
module SupportedLanguages =
    let all = [ "fsharp"; "python"; "typescript"; "javascript"; "csharp"; "java"; "go"; "rust" ]
    let isSupported lang = List.contains (lang.ToLower()) all
    let getLanguage (ext: string) : string option =
        match ext with
        | ".fs" | ".fsx" -> Some "fsharp"
        | ".py" -> Some "python"
        | ".ts" -> Some "typescript"
        | ".js" -> Some "javascript"
        | ".cs" -> Some "csharp"
        | ".java" -> Some "java"
        | ".go" -> Some "go"
        | ".rs" -> Some "rust"
        | _ -> None

    let isCodeFile (ext: string) : bool =
        match getLanguage ext with
        | Some _ -> true
        | None -> false

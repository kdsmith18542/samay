namespace Samay.Memory

open System
open System.Text.RegularExpressions

/// Tokenization and lexical similarity helpers shared by the memory store.
module Text =

    let private splitRegex = Regex("[^A-Za-z0-9_]+", RegexOptions.Compiled)

    let tokenize (s: string) : string list =
        if String.IsNullOrWhiteSpace s then []
        else
            splitRegex.Split(s.ToLowerInvariant())
            |> Array.filter (fun t -> t.Length >= 2)
            |> Array.distinct
            |> List.ofArray

    let tokenSet (s: string) : Set<string> = tokenize s |> Set.ofList

    let jaccard (a: Set<string>) (b: Set<string>) : float =
        if a.IsEmpty || b.IsEmpty then 0.0
        else
            let inter = Set.intersect a b |> Set.count
            let union = Set.union a b |> Set.count
            if union = 0 then 0.0 else float inter / float union

    /// Fraction of query tokens present in the document (0..1).
    let coverage (queryTokens: string list) (doc: string) : float =
        if List.isEmpty queryTokens then 0.0
        else
            let docTokens = tokenSet doc
            let hits = queryTokens |> List.filter docTokens.Contains |> List.length
            float hits / float queryTokens.Length

/// Small vector helpers.
module Vectors =

    let cosine (a: float32 array) (b: float32 array) : float =
        if a.Length = 0 || a.Length <> b.Length then 0.0
        else
            let mutable dot = 0.0
            let mutable na = 0.0
            let mutable nb = 0.0
            for i in 0 .. a.Length - 1 do
                dot <- dot + float a.[i] * float b.[i]
                na <- na + float a.[i] * float a.[i]
                nb <- nb + float b.[i] * float b.[i]
            if na <= 0.0 || nb <= 0.0 then 0.0
            else dot / (sqrt na * sqrt nb)

namespace Samay.Memory

open System.Threading.Tasks
open Samay.Core

/// Deterministic offline embedder based on feature hashing (FNV-1a).
/// This is not a neural embedding, but it gives useful lexical-semantic recall
/// with zero external dependencies and works fully air-gapped.
type HashEmbedder(?dimensions: int) =
    let dims = defaultArg dimensions 256

    static let fnv1a (s: string) : uint32 =
        let mutable hash = 2166136261u
        for c in s do
            hash <- hash ^^^ uint32 c
            hash <- hash * 16777619u
        hash

    static let features (text: string) : string list =
        let tokens = Text.tokenize text
        let bigrams = tokens |> List.pairwise |> List.map (fun (a, b) -> a + "_" + b)
        tokens @ bigrams

    /// Embed a single string into a unit-length vector.
    member _.Embed (text: string) : float32 array =
        let v = Array.zeroCreate<float32> dims
        for feature in features text do
            let h = fnv1a feature
            let bucket = int (h % uint32 dims)
            let sign = if ((h >>> 31) &&& 1u) = 1u then 1.0f else -1.0f
            v.[bucket] <- v.[bucket] + sign
        let mutable norm = 0.0f
        for x in v do
            norm <- norm + x * x
        if norm > 0.0f then
            let inv = 1.0f / sqrt norm
            for i in 0 .. dims - 1 do
                v.[i] <- v.[i] * inv
        v

    interface IEmbeddingClient with
        member _.Dimensions = dims
        member this.EmbedAsync(texts: string list, _ct) =
            Task.FromResult(texts |> List.map this.Embed)

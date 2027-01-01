namespace Samay.Memory

open System.Threading
open System.Threading.Tasks
open Samay.Core

/// One reworded question and the id of the document that answers it.
type RecallCase = {
    Query: string
    Expected: string
}

type RecallMetrics = {
    Cases: int
    HitsAt1: int
    HitsAt3: int
    RecallAt3: float
    MeanReciprocalRank: float
}

/// Measures how well an embedder finds the right document for reworded questions.
module RecallBenchmark =

    /// Score documents with the same hybrid vector + lexical formula as the memory store.
    let evaluateAsync (embedder: IEmbeddingClient) (documents: (string * string) list) (cases: RecallCase list) (ct: CancellationToken) : Task<RecallMetrics> = task {
        let! documentVectors = embedder.EmbedAsync(documents |> List.map snd, ct)
        let vectors =
            if documentVectors.Length = documents.Length then documentVectors
            else List.init documents.Length (fun _ -> [||])
        let indexed = List.zip documents vectors
        let mutable hitsAt1 = 0
        let mutable hitsAt3 = 0
        let mutable reciprocalRank = 0.0
        for case in cases do
            let! queryVectors = embedder.EmbedAsync([ case.Query ], ct)
            let queryVector =
                match queryVectors with
                | v :: _ -> v
                | [] -> [||]
            let queryTokens = Text.queryTokens case.Query
            let ranked =
                indexed
                |> List.map (fun ((id, text), vector) ->
                    let lex = Text.coverage queryTokens text
                    let cos = Vectors.cosine queryVector vector
                    let score = if cos > 0.0 then 0.6 * cos + 0.4 * lex else 0.7 * lex
                    id, score)
                |> List.sortByDescending snd
                |> List.map fst
            match ranked |> List.tryFindIndex (fun id -> id = case.Expected) with
            | Some 0 ->
                hitsAt1 <- hitsAt1 + 1
                hitsAt3 <- hitsAt3 + 1
                reciprocalRank <- reciprocalRank + 1.0
            | Some 1 ->
                hitsAt3 <- hitsAt3 + 1
                reciprocalRank <- reciprocalRank + 0.5
            | Some 2 ->
                hitsAt3 <- hitsAt3 + 1
                reciprocalRank <- reciprocalRank + (1.0 / 3.0)
            | Some index -> reciprocalRank <- reciprocalRank + 1.0 / float (index + 1)
            | None -> ()
        let count = List.length cases
        return {
            Cases = count
            HitsAt1 = hitsAt1
            HitsAt3 = hitsAt3
            RecallAt3 = if count = 0 then 0.0 else float hitsAt3 / float count
            MeanReciprocalRank = if count = 0 then 0.0 else reciprocalRank / float count
        }
    }

module Samay.Memory.Tests.LocalEmbeddingTests

open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory

[<Fact>]
let ``local embedder is deterministic, normalized and 64-dimensional`` () : Task = task {
    let embedder = LocalEmbeddingClient() :> IEmbeddingClient
    Assert.Equal(64, embedder.Dimensions)
    let! vectors = embedder.EmbedAsync([ "SQLite WAL mode"; "SQLite WAL mode"; "Café résumé" ], CancellationToken.None)
    Assert.Equal(3, vectors.Length)
    Assert.Equal<float32>(vectors.[0], vectors.[1])
    let norm = vectors.[0] |> Array.sumBy (fun x -> float x * float x) |> sqrt
    Assert.InRange(norm, 0.999, 1.001)
    let! normalized = embedder.EmbedAsync([ "cafe resume" ], CancellationToken.None)
    let similarity = Vectors.cosine vectors.[2] normalized.Head
    Assert.True(similarity > 0.95, sprintf "accent-stripped similarity was %.3f" similarity)
}

[<Fact>]
let ``local embedder places related concepts closer than unrelated ones`` () : Task = task {
    let embedder = LocalEmbeddingClient() :> IEmbeddingClient
    let! vectors =
        embedder.EmbedAsync(
            [ "The database is locked during writes"
              "SQLite busy timeout and WAL mode"
              "React component styling with CSS modules" ],
            CancellationToken.None)
    let related = Vectors.cosine vectors.[0] vectors.[1]
    let unrelated = Vectors.cosine vectors.[0] vectors.[2]
    Assert.True(related > 0.15, sprintf "related similarity was %.3f" related)
    Assert.True(related > unrelated + 0.15, sprintf "related %.3f vs unrelated %.3f" related unrelated)
}

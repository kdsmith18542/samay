module Samay.Memory.Tests.RecallBenchmarkTests

open System.Threading
open System.Threading.Tasks
open Xunit
open Samay.Core
open Samay.Memory

let private documents = [
    "sqlite-wal", "Enable WAL journal mode for SQLite and set busy_timeout to stop database is locked errors."
    "git-revert", "Roll back a bad release with git revert on the merge commit."
    "docker-cache", "Speed up Docker builds by caching dependency layers before copying source code."
    "https-cert", "Renew the TLS certificate with certbot and reload nginx after the challenge."
    "react-state", "Use React useState and useEffect for component state in the settings form."
    "pytest-fixture", "Make pytest fixtures function scoped so tests do not share mutable state."
    "windows-slash", "Normalize backslashes to forward slashes in paths returned on Windows."
    "json-lines", "Stream JSON-RPC messages as one JSON object per line over stdin and stdout."
    "sqlite-index", "Create an index on project id to speed up filtered queries."
    "secret-redact", "Redact API keys, tokens and secrets before storing captured command output."
]

let private cases = [
    { Query = "why can't sqlite write concurrently"; Expected = "sqlite-wal" }
    { Query = "how do I undo a deployment"; Expected = "git-revert" }
    { Query = "make docker image build quicker"; Expected = "docker-cache" }
    { Query = "automatic https certificate renewal"; Expected = "https-cert" }
    { Query = "react component re-render state hook"; Expected = "react-state" }
    { Query = "isolate test data between test runs"; Expected = "pytest-fixture" }
    { Query = "windows file path separator problem"; Expected = "windows-slash" }
    { Query = "stdio protocol line delimited json"; Expected = "json-lines" }
    { Query = "speed up database lookup by project"; Expected = "sqlite-index" }
    { Query = "hide passwords in logs"; Expected = "secret-redact" }
]

[<Fact>]
let ``recall benchmark keeps the hash embedder baseline`` () : Task = task {
    let embedder = HashEmbedder() :> IEmbeddingClient
    let! metrics = RecallBenchmark.evaluateAsync embedder documents cases CancellationToken.None
    Assert.Equal(10, metrics.Cases)
    Assert.True(metrics.RecallAt3 >= 0.8, sprintf "Recall@3 was %.2f" metrics.RecallAt3)
    Assert.True(metrics.MeanReciprocalRank >= 0.6, sprintf "MRR was %.2f" metrics.MeanReciprocalRank)
}

[<Fact>]
let ``local neural embedder beats the hash embedder on reworded questions`` () : Task = task {
    let local = LocalEmbeddingClient() :> IEmbeddingClient
    let hash = HashEmbedder() :> IEmbeddingClient
    let! localMetrics = RecallBenchmark.evaluateAsync local documents cases CancellationToken.None
    let! hashMetrics = RecallBenchmark.evaluateAsync hash documents cases CancellationToken.None
    Assert.True(localMetrics.RecallAt3 >= 0.9, sprintf "local Recall@3 was %.2f" localMetrics.RecallAt3)
    Assert.True(localMetrics.MeanReciprocalRank >= 0.85, sprintf "local MRR was %.2f" localMetrics.MeanReciprocalRank)
    Assert.True(localMetrics.MeanReciprocalRank > hashMetrics.MeanReciprocalRank)
}

[<Fact>]
let ``recall benchmark reports misses accurately`` () : Task = task {
    let embedder = HashEmbedder() :> IEmbeddingClient
    let missing = [ { Query = "completely unrelated words"; Expected = "no-such-document" } ]
    let! metrics = RecallBenchmark.evaluateAsync embedder documents missing CancellationToken.None
    Assert.Equal(1, metrics.Cases)
    Assert.Equal(0, metrics.HitsAt1)
    Assert.Equal(0, metrics.HitsAt3)
    Assert.Equal(0.0, metrics.RecallAt3)
    Assert.Equal(0.0, metrics.MeanReciprocalRank)
}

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
    { Query = "database locked while writing"; Expected = "sqlite-wal" }
    { Query = "undo a merge that broke production"; Expected = "git-revert" }
    { Query = "make container builds faster"; Expected = "docker-cache" }
    { Query = "renew tls certificate"; Expected = "https-cert" }
    { Query = "why does my react form not update"; Expected = "react-state" }
    { Query = "tests share state between cases"; Expected = "pytest-fixture" }
    { Query = "windows paths use backslashes"; Expected = "windows-slash" }
    { Query = "json rpc messages newline separated"; Expected = "json-lines" }
    { Query = "query filtering is slow on project id"; Expected = "sqlite-index" }
    { Query = "redact secrets from captured commands"; Expected = "secret-redact" }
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

namespace Samay.Brain

open System
open Samay.Brain.Types
open Samay.Brain.Config
open Samay.Brain.VectorIndex

module SemanticSearch =

    let search (config: AppConfig) (queryText: string) (projectId: string) (maxResults: int) =
        async {
            let manager = VectorIndex.createVectorIndexManager config
            let! result = VectorIndex.querySemanticContext manager queryText projectId maxResults
            VectorIndex.dispose manager
            return result
        }

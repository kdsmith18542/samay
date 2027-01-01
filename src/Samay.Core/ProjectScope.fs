namespace Samay.Core

open System
open System.Threading.Tasks

/// Views of the stores that are limited to one project. Records of other projects look as if they don't exist.
module ProjectScope =

    let private own (projectId: string) (projectOf: 'record -> string) (record: 'record option) =
        record |> Option.filter (fun r -> projectOf r = projectId)

    let private refuse (projectId: string) =
        raise (InvalidOperationException(sprintf "Only project '%s' is available." projectId))

    let memory (projectId: string) (inner: IMemoryStore) : IMemoryStore =
        let get id ct = task {
            let! record = inner.GetAsync(id, ct)
            return own projectId (fun (r: MemoryRecord) -> r.ProjectId) record
        }
        /// A record may be written when it belongs to the project and doesn't replace another project's.
        let checkWrite (record: MemoryRecord) ct = task {
            let! existing = inner.GetAsync(record.Id, ct)
            if record.ProjectId <> projectId || existing |> Option.exists (fun r -> r.ProjectId <> projectId) then
                refuse projectId
        }
        { new IMemoryStore with
            member _.InitializeAsync ct = inner.InitializeAsync ct
            member _.StoreAsync(record, ct) = task {
                do! checkWrite record ct
                return! inner.StoreAsync(record, ct)
            }
            member _.GetAsync(id, ct) = get id ct
            member _.SearchAsync(query, ct) = inner.SearchAsync({ query with ProjectId = Some projectId }, ct)
            member _.RecentAsync(_, limit, ct) = inner.RecentAsync(Some projectId, limit, ct)
            member _.RecentExcludingKindsAsync(_, kinds, limit, ct) =
                inner.RecentExcludingKindsAsync(Some projectId, kinds, limit, ct)
            member _.RecentFilteredAsync(_, kind, excludeKinds, limit, ct) =
                inner.RecentFilteredAsync(Some projectId, kind, excludeKinds, limit, ct)
            member _.DeleteAsync(id, ct) = task {
                let! record = get id ct
                if record.IsNone then return false else return! inner.DeleteAsync(id, ct)
            }
            member _.ListByKindAsync(_, kinds, ct) = inner.ListByKindAsync(projectId, kinds, ct)
            member _.ApplyAsync(upserts, deleteIds, ct) = task {
                for record in upserts do
                    do! checkWrite record ct
                let owned = ResizeArray()
                for id in deleteIds do
                    let! record = get id ct
                    if record.IsSome then owned.Add id
                return! inner.ApplyAsync(upserts, List.ofSeq owned, ct)
            } }

    let learning (projectId: string) (inner: ILearningStore) : ILearningStore =
        let workflow id ct = task {
            let! record = inner.GetWorkflowAsync(id, ct)
            return own projectId (fun (r: WorkflowRecord) -> r.ProjectId) record
        }
        let failure id ct = task {
            let! record = inner.GetFailureAsync(id, ct)
            return own projectId (fun (r: FailureRecord) -> r.ProjectId) record
        }
        { new ILearningStore with
            member _.RecordWorkflowAsync(record, ct) =
                if record.ProjectId <> projectId then refuse projectId
                inner.RecordWorkflowAsync(record, ct)
            member _.SearchWorkflowsAsync(query, _, limit, ct) = inner.SearchWorkflowsAsync(query, Some projectId, limit, ct)
            member _.GetWorkflowAsync(id, ct) = workflow id ct
            member _.RecordFailureAsync(record, ct) =
                if record.ProjectId <> projectId then refuse projectId
                inner.RecordFailureAsync(record, ct)
            member _.SearchFailuresAsync(query, _, limit, ct) = inner.SearchFailuresAsync(query, Some projectId, limit, ct)
            member _.ListFailuresAsync(_, limit, ct) = inner.ListFailuresAsync(Some projectId, limit, ct)
            member _.GetFailureAsync(id, ct) = failure id ct
            member _.LinkFailureToWorkflowAsync(failureId, workflowId, ct) = task {
                let! record = failure failureId ct
                if record.IsNone then return false else return! inner.LinkFailureToWorkflowAsync(failureId, workflowId, ct)
            }
            member _.DeleteWorkflowAsync(id, ct) = task {
                let! record = workflow id ct
                if record.IsNone then return false else return! inner.DeleteWorkflowAsync(id, ct)
            }
            member _.DeleteFailureAsync(id, ct) = task {
                let! record = failure id ct
                if record.IsNone then return false else return! inner.DeleteFailureAsync(id, ct)
            } }

    let stats (projectId: string) (inner: IStatsStore) : IStatsStore =
        { new IStatsStore with
            member _.GetProjectStatsAsync(_, since, ct) = inner.GetProjectStatsAsync(Some projectId, since, ct) }

namespace Samay.Core

open System
open System.Text
open System.Threading
open System.Threading.Tasks

/// Human- and LLM-readable formatting for memory, workflows and context bundles.
module Formatting =

    let private truncate (maxLen: int) (s: string) =
        if isNull s then ""
        elif s.Length <= maxLen then s
        else s.Substring(0, maxLen) + "..."

    let formatMemoryRecord (r: MemoryRecord) =
        let tags = if r.Tags.IsEmpty then "" else sprintf " tags=%s" (String.concat "," r.Tags)
        sprintf "[%s] %s (id=%s project=%s%s, created=%s)\n%s"
            r.Kind r.Title r.Id r.ProjectId tags (r.CreatedAt.ToString("yyyy-MM-dd")) (truncate 1200 r.Content)

    let formatMemoryHit (h: MemoryHit) =
        sprintf "%s\nscore=%.3f via=%s" (formatMemoryRecord h.Record) h.Score h.MatchedBy

    let formatMemoryHits (hits: MemoryHit list) =
        if hits.IsEmpty then "No matching memories."
        else hits |> List.map formatMemoryHit |> String.concat "\n\n"

    let formatWorkflow (w: WorkflowRecord) =
        let evidence = if String.IsNullOrWhiteSpace w.Evidence then "" else "\nEvidence: " + truncate 500 w.Evidence
        sprintf "[workflow #%d] %s (project=%s, verified=%b, created=%s)\nDescription: %s\nPlan: %s\nResult: %s%s"
            w.Id w.Title w.ProjectId w.Verified (w.CreatedAt.ToString("yyyy-MM-dd"))
            (truncate 500 w.Description) (truncate 1500 w.Plan) (truncate 1500 w.Result) evidence

    let formatWorkflows (items: WorkflowRecord list) =
        if items.IsEmpty then "No matching workflows."
        else items |> List.map formatWorkflow |> String.concat "\n\n"

    let formatFailure (f: FailureRecord) =
        let solved =
            match f.ResolvedByWorkflowId with
            | Some workflowId -> sprintf ", solved_by_workflow=#%d" workflowId
            | None -> ""
        sprintf "[failure #%d] %s (project=%s, created=%s%s)\nDescription: %s\nError: %s\nAttempt: %s"
            f.Id f.Title f.ProjectId (f.CreatedAt.ToString("yyyy-MM-dd")) solved
            (truncate 400 f.Description) (truncate 400 f.Error) (truncate 600 f.Attempt)

    let formatFailures (items: FailureRecord list) =
        if items.IsEmpty then "No recorded failures."
        else items |> List.map formatFailure |> String.concat "\n\n"

    let formatFailureWithSolution (f: FailureRecord) (workflow: WorkflowRecord option) =
        match workflow with
        | Some w ->
            let solution = if String.IsNullOrWhiteSpace w.Result then w.Plan else w.Result
            sprintf "%s\nSolved by workflow #%d: %s\nResult: %s"
                (formatFailure f) w.Id w.Title (truncate 800 solution)
        | None -> formatFailure f

    let formatFailuresWithSolutions (items: (FailureRecord * WorkflowRecord option) list) =
        if items.IsEmpty then "No recorded failures."
        else items |> List.map (fun (failure, workflow) -> formatFailureWithSolution failure workflow) |> String.concat "\n\n"

    /// Fetch the workflow linked to each failure, when there is one.
    let resolveFailureWorkflowsAsync (learning: ILearningStore) (failures: FailureRecord list) (ct: CancellationToken) : Task<(FailureRecord * WorkflowRecord option) list> = task {
        let results = ResizeArray<FailureRecord * WorkflowRecord option>()
        for failure in failures do
            match failure.ResolvedByWorkflowId with
            | Some workflowId ->
                let! workflow = learning.GetWorkflowAsync(workflowId, ct)
                results.Add(failure, workflow)
            | None -> results.Add(failure, None)
        return List.ofSeq results
    }

    let formatContextWithSolutions (hits: MemoryHit list) (workflows: WorkflowRecord list) (failures: (FailureRecord * WorkflowRecord option) list) =
        let sb = StringBuilder()
        sb.AppendLine("## Known failed attempts") |> ignore
        sb.AppendLine(if failures.IsEmpty then "No matching failures." else formatFailuresWithSolutions failures) |> ignore
        sb.AppendLine() |> ignore
        sb.AppendLine("## Project memory") |> ignore
        sb.AppendLine(formatMemoryHits hits) |> ignore
        sb.AppendLine() |> ignore
        sb.AppendLine("## Related workflows") |> ignore
        sb.AppendLine(formatWorkflows workflows) |> ignore
        sb.ToString().Trim()

    let formatContext (hits: MemoryHit list) (workflows: WorkflowRecord list) (failures: FailureRecord list) =
        formatContextWithSolutions hits workflows (failures |> List.map (fun f -> f, None))

module Samay.Brain.WorkingMemory

open System
open System.Collections.Concurrent
open Samay.Brain.Types
open Samay.Brain.Config

/// Working memory for storing agent's temporary state during issue resolution
module WorkingMemory =

    /// Working memory entry for an issue
    type WorkingMemoryEntry = {
        IssueId: string
        Plan: string
        InitialCode: string
        Tests: string
        GeneratedCode: string
        Timestamp: DateTimeOffset
        Status: string // "planning", "executing", "verifying", "completed", "failed"
    }

    /// In-memory storage for working memory (in production, this could be persisted)
    let private workingMemoryStore = ConcurrentDictionary<string, WorkingMemoryEntry>()

    /// Save working memory for an issue
    let saveWorkingMemory (issueId: string) (entry: WorkingMemoryEntry) =
        workingMemoryStore.AddOrUpdate(issueId, entry, fun _ _ -> entry)
        printfn $"Saved working memory for issue {issueId}"

    /// Get working memory for an issue
    let getWorkingMemory (issueId: string) =
        match workingMemoryStore.TryGetValue(issueId) with
        | true, entry -> Some entry
        | false, _ -> None

    /// Update working memory status
    let updateStatus (issueId: string) (status: string) =
        match getWorkingMemory issueId with
        | Some entry ->
            let updatedEntry = { entry with Status = status; Timestamp = DateTimeOffset.Now }
            saveWorkingMemory issueId updatedEntry
        | None ->
            printfn $"Warning: No working memory found for issue {issueId}"

    /// Update working memory with generated code
    let updateGeneratedCode (issueId: string) (code: string) =
        match getWorkingMemory issueId with
        | Some entry ->
            let updatedEntry = { entry with GeneratedCode = code; Timestamp = DateTimeOffset.Now }
            saveWorkingMemory issueId updatedEntry
        | None ->
            printfn $"Warning: No working memory found for issue {issueId}"

    /// Update working memory with tests
    let updateTests (issueId: string) (tests: string) =
        match getWorkingMemory issueId with
        | Some entry ->
            let updatedEntry = { entry with Tests = tests; Timestamp = DateTimeOffset.Now }
            saveWorkingMemory issueId updatedEntry
        | None ->
            printfn $"Warning: No working memory found for issue {issueId}"

    /// Clear working memory for an issue (after completion)
    let clearWorkingMemory (issueId: string) =
        match workingMemoryStore.TryRemove(issueId) with
        | true, _ -> printfn $"Cleared working memory for issue {issueId}"
        | false, _ -> printfn $"No working memory found for issue {issueId}"

    /// Get all working memory entries
    let getAllWorkingMemory () =
        workingMemoryStore.Values |> Seq.toList

    /// Get working memory entries by status
    let getWorkingMemoryByStatus (status: string) =
        workingMemoryStore.Values 
        |> Seq.filter (fun entry -> entry.Status = status)
        |> Seq.toList

    /// Check if working memory exists for an issue
    let hasWorkingMemory (issueId: string) =
        workingMemoryStore.ContainsKey(issueId)

    /// Create initial working memory for an issue
    let createWorkingMemory (issueId: string) (plan: string) =
        let entry = {
            IssueId = issueId
            Plan = plan
            InitialCode = ""
            Tests = ""
            GeneratedCode = ""
            Timestamp = DateTimeOffset.Now
            Status = "planning"
        }
        saveWorkingMemory issueId entry
        entry

    /// Get working memory summary for an issue
    let getWorkingMemorySummary (issueId: string) =
        match getWorkingMemory issueId with
        | Some entry ->
            {
                Plan = entry.Plan
                InitialCode = entry.InitialCode
                Tests = entry.Tests
            }
        | None ->
            // Return placeholder data if no working memory exists
            {
                Plan = $"Plan for issue {issueId}"
                InitialCode = $"Initial code for issue {issueId}"
                Tests = $"Tests for issue {issueId}"
            } 
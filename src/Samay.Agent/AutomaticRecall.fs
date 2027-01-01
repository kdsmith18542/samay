namespace Samay.Agent

open System
open System.IO
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Samay.Core
open Samay.Memory

/// Finds the past failures and workflows that fit a prompt, for the Claude Code hook, the OpenCode plugin and `samay recall`.
module AutomaticRecall =

    /// How long the hooks wait for recall before the prompt goes on without it.
    let timeLimit = TimeSpan.FromSeconds 2.0

    let private maxRecords = 1000
    // Claude Code moves longer texts to a file.
    let private largestText = 9000

    let private folderName (path: string) =
        let name = path.Trim().TrimEnd('/', '\\').Split([| '/'; '\\' |]) |> Array.last
        if String.IsNullOrWhiteSpace name || name.EndsWith ':' then "default" else name

    /// The text to add to a prompt, or "" when recall is off or nothing fits. `folders` are the folders the project
    /// is open in; the first one names the project unless an id is given.
    let findAsync (config: SamayConfig) (projectId: string option) (folders: string list) (prompt: string) (ct: CancellationToken) : Task<string> = task {
        if not config.Recall.Enabled || config.Recall.MaxChars <= 0 || String.IsNullOrWhiteSpace prompt then return ""
        else
            let folders = folders |> List.filter (fun f -> not (String.IsNullOrWhiteSpace f))
            let id =
                match projectId |> Option.filter (fun s -> not (String.IsNullOrWhiteSpace s)) with
                | Some given -> given.Trim()
                | None -> folders |> List.tryHead |> Option.map folderName |> Option.defaultValue "default"
            let store = SqliteMemoryStore(config.DbPath, SamayAgent.createEmbedder config)
            let! failures, workflows = store.ReadForRecallAsync(id, maxRecords, ct)
            return
                Recall.select id folders prompt failures workflows
                |> Recall.format (min config.Recall.MaxChars largestText)
    }

    /// Run a recall that gives up after `limit` and turns every error into "", so that it never holds up a prompt.
    let withinAsync (limit: TimeSpan) (find: CancellationToken -> Task<string>) : Task<string> = task {
        use cts = new CancellationTokenSource(limit)
        let work = Task.Run<string>(Func<Task<string>>(fun () -> find cts.Token))
        let! finished = Task.WhenAny(work :> Task, Task.Delay limit)
        if Object.ReferenceEquals(finished, work) && work.IsCompletedSuccessfully then return work.Result
        else return ""
    }

    /// Claude Code's output format for text that is added next to the prompt.
    let claudeCodeOutput (text: string) : string =
        let output = JsonObject()
        output.["hookEventName"] <- JsonValue.Create "UserPromptSubmit"
        output.["additionalContext"] <- JsonValue.Create text
        let root = JsonObject()
        root.["hookSpecificOutput"] <- output
        root.ToJsonString()

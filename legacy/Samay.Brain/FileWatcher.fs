namespace Samay.Brain

open System
open System.IO
open System.Collections.Concurrent
open Microsoft.Extensions.Logging
open Commands

/// Enhanced file system watching for proactive development assistance.
module FileWatcher =

    type FileWatcherConfig = {
        EnableProactiveAnalysis: bool
        WatchedExtensions: string[]
        DebounceMs: int
        NotificationLevel: string
    }

    type FileChangeEvent = {
        FilePath: string
        ChangeType: string
        Timestamp: DateTime
        AnalysisResult: {|
            SuggestedAction: string
            Severity: string
            Message: string
        |} option
    }

    type FileWatcherInstance = {
        Watcher: FileSystemWatcher
        Logger: ILogger
        CommandContext: CommandContext
        Config: FileWatcherConfig
        WatchedPaths: Set<string>
        mutable IsDisposed: bool
    }

    // Global state for managing multiple watchers
    let private activeWatchers = ConcurrentDictionary<string, FileWatcherInstance>()
    let private globalConfig = ref {
        EnableProactiveAnalysis = true
        WatchedExtensions = [| ".fs"; ".fsx"; ".ts"; ".tsx"; ".js"; ".jsx"; ".py"; ".cs"; ".json"; ".md" |]
        DebounceMs = 500
        NotificationLevel = "proactive-only"
    }

    /// Event for sending notifications to the frontend
    let mutable OnFileChangeEvent: (FileChangeEvent -> unit) option = None

    /// Initialize the file watcher system with configuration.
    let initialize (config: FileWatcherConfig) (logger: ILogger) : bool =
        try
            globalConfig := config
            logger.LogInformation($"File watcher system initialized with config: {config}")
            true
        with
        | ex ->
            logger.LogError($"Failed to initialize file watcher: {ex.Message}")
            false

    /// Determines if a file should trigger proactive analysis.
    let private shouldTriggerProactiveAnalysis (filePath: string) (config: FileWatcherConfig) : bool =
        if not config.EnableProactiveAnalysis then false
        else
            let extension = Path.GetExtension(filePath).ToLowerInvariant()
            Array.contains extension config.WatchedExtensions

    /// Gets the suggested action for a file change.
    let private getSuggestedAction (changeType: WatcherChangeTypes) (filePath: string) : string option =
        let extension = Path.GetExtension(filePath).ToLowerInvariant()
        match changeType with
        | WatcherChangeTypes.Created ->
            match extension with
            | ".fs" | ".fsx" -> Some "docstring"
            | ".ts" | ".tsx" | ".js" | ".jsx" | ".py" -> Some "analyze"
            | _ -> None
        | WatcherChangeTypes.Changed ->
            match extension with
            | ".fs" | ".fsx" -> Some "review"
            | ".ts" | ".tsx" | ".js" | ".jsx" | ".py" -> Some "analyze"
            | ".cs" -> Some "optimize"
            | _ -> None
        | _ -> None

    /// Sends a file change notification to the frontend.
    let private notifyFileChange (event: FileChangeEvent) : unit =
        match OnFileChangeEvent with
        | Some handler -> 
            try
                handler event
            with
            | ex -> 
                Console.WriteLine($"Error sending file change notification: {ex.Message}")
        | None -> ()

    /// Creates a new FileWatcher instance for a specific path.
    let create (path: string) (includeSubdirectories: bool) (logger: ILogger) (commandContext: CommandContext) : FileWatcherInstance =
        let watcher = new FileSystemWatcher(path)
        watcher.IncludeSubdirectories <- includeSubdirectories
        watcher.NotifyFilter <- NotifyFilters.LastWrite ||| NotifyFilters.FileName ||| NotifyFilters.DirectoryName
        
        let instance = {
            Watcher = watcher
            Logger = logger
            CommandContext = commandContext
            Config = !globalConfig
            WatchedPaths = Set.empty.Add(path)
            IsDisposed = false
        }

        // Enhanced event handlers with proactive analysis
        watcher.Changed.Add(fun e -> 
            if not instance.IsDisposed then
                logger.LogInformation($"File changed: {e.FullPath} ({e.ChangeType})")
                
                let suggestedAction = getSuggestedAction e.ChangeType e.FullPath
                
                // Create change event
                let changeEvent = {
                    FilePath = e.FullPath
                    ChangeType = e.ChangeType.ToString()
                    Timestamp = DateTime.UtcNow
                    AnalysisResult = 
                        suggestedAction |> Option.map (fun action -> {|
                            SuggestedAction = action
                            Severity = "info"
                            Message = $"Suggested action: {action}"
                        |})
                }
                
                // Notify frontend
                notifyFileChange changeEvent
                
                // Trigger proactive analysis if enabled
                if shouldTriggerProactiveAnalysis e.FullPath instance.Config then
                    match suggestedAction with
                    | Some action ->
                        task {
                            try
                                match action with
                                | "review" -> 
                                    do! CommandHandler.executeCommand commandContext (SlashCommand.Review(e.FullPath)) |> Async.StartAsTask |> Async.Ignore
                                | "docstring" ->
                                    do! CommandHandler.executeCommand commandContext (SlashCommand.Docstring(e.FullPath, None, None)) |> Async.StartAsTask |> Async.Ignore
                                | "analyze" ->
                                    do! CommandHandler.executeCommand commandContext (SlashCommand.Analyze(e.FullPath)) |> Async.StartAsTask |> Async.Ignore
                                | "optimize" ->
                                    do! CommandHandler.executeCommand commandContext (SlashCommand.Optimize(e.FullPath)) |> Async.StartAsTask |> Async.Ignore
                                | _ -> ()
                                logger.LogInformation($"Proactive {action} completed for {e.FullPath}")
                            with
                            | ex -> logger.LogError($"Proactive analysis failed for {e.FullPath}: {ex.Message}")
                        }
                    | None -> ()
        )

        watcher.Created.Add(fun e -> 
            if not instance.IsDisposed then
                logger.LogInformation($"File created: {e.FullPath}")
                
                let changeEvent = {
                    FilePath = e.FullPath
                    ChangeType = "Created"
                    Timestamp = DateTime.UtcNow
                    AnalysisResult = 
                        getSuggestedAction WatcherChangeTypes.Created e.FullPath |> Option.map (fun action -> {|
                            SuggestedAction = action
                            Severity = "info"
                            Message = $"New file detected, suggested action: {action}"
                        |})
                }
                
                notifyFileChange changeEvent
                
                // Trigger proactive docstring generation for new F# files
                if shouldTriggerProactiveAnalysis e.FullPath instance.Config then
                    let extension = Path.GetExtension(e.FullPath).ToLowerInvariant()
                    if extension = ".fs" || extension = ".fsx" then
                        task {
                            try
                                do! CommandHandler.executeCommand commandContext (SlashCommand.Docstring(e.FullPath, None, None)) |> Async.StartAsTask |> Async.Ignore
                                logger.LogInformation($"Proactive docstring generation completed for {e.FullPath}")
                            with
                            | ex -> logger.LogError($"Proactive docstring generation failed for {e.FullPath}: {ex.Message}")
                        }
        )

        watcher.Deleted.Add(fun e -> 
            if not instance.IsDisposed then
                logger.LogInformation($"File deleted: {e.FullPath}")
                
                let changeEvent = {
                    FilePath = e.FullPath
                    ChangeType = "Deleted"
                    Timestamp = DateTime.UtcNow
                    AnalysisResult = None
                }
                
                notifyFileChange changeEvent
        )

        watcher.Renamed.Add(fun e -> 
            if not instance.IsDisposed then
                logger.LogInformation($"File renamed: {e.OldFullPath} to {e.FullPath}")
                
                let changeEvent = {
                    FilePath = e.FullPath
                    ChangeType = "Renamed"
                    Timestamp = DateTime.UtcNow
                    AnalysisResult = None
                }
                
                notifyFileChange changeEvent
        )

        instance

    /// Starts watching a specific path.
    let watchPath (path: string) (recursive: bool) (extensions: string[]) (logger: ILogger) (commandContext: CommandContext) : bool =
        try
            if activeWatchers.ContainsKey(path) then
                logger.LogInformation($"Already watching path: {path}")
                true
            else
                let instance = create path recursive logger commandContext
                if activeWatchers.TryAdd(path, instance) then
                    instance.Watcher.EnableRaisingEvents <- true
                    logger.LogInformation($"Started watching path: {path}")
                    true
                else
                    instance.Watcher.Dispose()
                    false
        with
        | ex ->
            logger.LogError($"Failed to start watching path {path}: {ex.Message}")
            false

    /// Stops watching a specific path.
    let unwatchPath (path: string) (logger: ILogger) : bool =
        try
            match activeWatchers.TryRemove(path) with
            | true, instance ->
                instance.IsDisposed <- true
                instance.Watcher.EnableRaisingEvents <- false
                instance.Watcher.Dispose()
                logger.LogInformation($"Stopped watching path: {path}")
                true
            | false, _ ->
                logger.LogWarning($"Path not being watched: {path}")
                false
        with
        | ex ->
            logger.LogError($"Failed to stop watching path {path}: {ex.Message}")
            false

    /// Starts the file watcher instance.
    let start (instance: FileWatcherInstance) = 
        if not instance.IsDisposed then
            instance.Watcher.EnableRaisingEvents <- true
            instance.Logger.LogInformation($"File watcher started for: {instance.Watcher.Path}")

    /// Stops the file watcher and disposes its resources.
    let dispose (instance: FileWatcherInstance) =
        if not instance.IsDisposed then
            instance.IsDisposed <- true
            instance.Watcher.EnableRaisingEvents <- false
            instance.Watcher.Dispose()
            instance.Logger.LogInformation($"File watcher stopped for: {instance.Watcher.Path}")

    /// Gets the list of currently watched paths.
    let getWatchedPaths () : string[] =
        activeWatchers.Keys |> Seq.toArray

    /// Updates the global configuration.
    let updateConfig (newConfig: FileWatcherConfig) (logger: ILogger) : bool =
        try
            globalConfig := newConfig
            logger.LogInformation($"File watcher configuration updated: {newConfig}")
            true
        with
        | ex ->
            logger.LogError($"Failed to update configuration: {ex.Message}")
            false

    /// Gets the current configuration.
    let getConfig () : FileWatcherConfig = !globalConfig

    /// Disposes all active watchers.
    let disposeAll (logger: ILogger) : unit =
        try
            for kvp in activeWatchers do
                dispose kvp.Value
            activeWatchers.Clear()
            logger.LogInformation("All file watchers disposed")
        with
        | ex ->
            logger.LogError($"Error disposing file watchers: {ex.Message}")

    /// Sets the event handler for file change notifications.
    let setFileChangeHandler (handler: FileChangeEvent -> unit) : unit =
        OnFileChangeEvent <- Some handler

    /// Manually injects a file change event (for testing).
    let injectFileChange (filePath: string) (changeType: string) (logger: ILogger) : unit =
        try
            let changeEvent = {
                FilePath = filePath
                ChangeType = changeType
                Timestamp = DateTime.UtcNow
                AnalysisResult = None
            }
            notifyFileChange changeEvent
            logger.LogInformation($"Manually injected file change: {filePath} ({changeType})")
        with
        | ex ->
            logger.LogError($"Failed to inject file change: {ex.Message}") 
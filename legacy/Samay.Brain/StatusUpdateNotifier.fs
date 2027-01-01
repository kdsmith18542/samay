module StatusUpdateNotifier

/// <summary>
/// Global notifier for status updates from agent processes
/// This allows the API layer to register a listener for real-time status updates
/// </summary>
    
    /// Type for status update listener function
    type StatusListener = string -> unit
    
    /// Current registered listener (mutable for global access)
    let mutable currentListener: StatusListener option = None
    
    /// <summary>
    /// Register a status update listener
    /// </summary>
    let registerListener (listener: StatusListener) =
        currentListener <- Some listener
    
    /// <summary>
    /// Unregister the status update listener
    /// </summary>
    let unregisterListener () =
        currentListener <- None

namespace Samay.Brain

open System
open System.IO
open System.Text.Json
open System.Text.Json.Serialization
open System.Threading.Tasks
open Types

/// Manages structured logging for the Samay agent.
module LogManager =
    [<CLIMutable>]
    type LogEntry = {
        [<JsonPropertyName("timestamp")>]
        Timestamp: DateTimeOffset
        [<JsonPropertyName("level")>]
        Level: string
        [<JsonPropertyName("message")>]
        Message: string
        [<JsonPropertyName("projectId")>]
        ProjectId: string option
        [<JsonPropertyName("exception")>]
        Exception: string option
        [<JsonPropertyName("properties")>]
        Properties: Map<string, obj> option
    }

    type LogLevel =
        | Debug
        | Info
        | Warning
        | Error
        | Fatal
        
        override this.ToString() =
            match this with
            | Debug -> "Debug"
            | Info -> "Info"
            | Warning -> "Warning"
            | Error -> "Error"
            | Fatal -> "Fatal"

    type LogManagerState = {
        LogFile: string
        MinLogLevel: LogLevel
        JsonOptions: JsonSerializerOptions
    }

    let private defaultJsonOptions = 
        let options = JsonSerializerOptions(WriteIndented = false)
        options.Converters.Add(JsonFSharpConverter())
        options

    /// Creates a new log manager with the specified configuration
    let create (logDirectory: string) (minLogLevel: LogLevel) =
        let logFile = Path.Combine(logDirectory, "samay.log")
        
        // Ensure log directory exists
        Directory.CreateDirectory(logDirectory) |> ignore
        
        { 
            LogFile = logFile
            MinLogLevel = minLogLevel
            JsonOptions = defaultJsonOptions 
        }

    /// Writes a log entry to the log file
    let private writeLog (state: LogManagerState) (entry: LogEntry) =
        try
            let json = JsonSerializer.Serialize(entry, state.JsonOptions) + Environment.NewLine
            File.AppendAllText(state.LogFile, json)
        with ex ->
            // If logging fails, write to console as fallback
            Console.Error.WriteLine($"Failed to write to log file: {ex.Message}")

    /// Logs a message with the specified level
    let private log (state: LogManagerState) level message (projectId: string option) (exn: exn option) (properties: Map<string, obj> option) =
        if level >= state.MinLogLevel then
            let entry = {
                Timestamp = DateTimeOffset.UtcNow
                Level = string level
                Message = message
                ProjectId = projectId
                Exception = exn |> Option.map (fun e -> e.ToString())
                Properties = properties
            }
            writeLog state entry

    /// Logs a debug message
    let debug (state: LogManagerState) message projectId =
        log state Debug message projectId None None

    /// Logs an informational message
    let info (state: LogManagerState) message projectId =
        log state Info message projectId None None

    /// Logs a warning message
    let warning (state: LogManagerState) message projectId =
        log state Warning message projectId None None

    /// Logs an error message
    let error (state: LogManagerState) message (exn: exn) projectId =
        log state Error message projectId (Some exn) None

    /// Logs a fatal error message
    let fatal (state: LogManagerState) message (exn: exn) projectId =
        log state Fatal message projectId (Some exn) None

    /// Logs an interaction
    let logInteraction (state: LogManagerState) (interaction: Interaction) =
        let properties = 
            [
                "interaction_id", box interaction.Id
                "role", box interaction.Role
                "content_length", box interaction.Content.Length
                "quality_rating", box interaction.QualityRating
            ]
            |> Map.ofList
            
        log state Info "Interaction processed" (Some interaction.ProjectId) None (Some properties)
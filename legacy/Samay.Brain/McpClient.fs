namespace Samay.Brain

open System
open System.Net
open System.Net.Sockets
open System.Text
open System.Threading.Tasks
open Argu
open Samay.Brain.Types

module McpClient = 
    /// Configuration for MCP client
    type McpConfig = {
        Server: string
        Port: int
        Protocol: string
        Timeout: int
        Verbose: bool
        ConfigFile: string option
        Command: string option
    }

    /// MCP message types
    type McpMessage = {
        Id: string
        Method: string
        Params: Map<string, obj>
        Result: obj option
        Error: string option
    }

    /// Parse MCP arguments into configuration
    let parseArgs (args: McpArgs list) =
        let mutable config = {
            Server = "localhost"
            Port = 8080
            Protocol = "1.0"
            Timeout = 30
            Verbose = false
            ConfigFile = None
            Command = None
        }
        
        for arg in args do
            match arg with
            | McpArgs.Server server -> config <- { config with Server = server }
            | McpArgs.Port port -> config <- { config with Port = port }
            | McpArgs.Protocol protocol -> config <- { config with Protocol = protocol }
            | McpArgs.Timeout timeout -> config <- { config with Timeout = timeout }
            | McpArgs.Verbose -> config <- { config with Verbose = true }
            | McpArgs.Config path -> config <- { config with ConfigFile = Some path }
            | McpArgs.Command cmd -> config <- { config with Command = Some cmd }
        
        config

    /// Create MCP message
    let createMessage (method: string) (params': Map<string, obj>) (id: string) =
        {
            Id = id
            Method = method
            Params = params'
            Result = None
            Error = None
        }

    /// Serialize MCP message to JSON
    let serializeMessage (message: McpMessage) =
        let json = System.Text.Json.JsonSerializer.Serialize(message)
        json + "\n"

    /// Deserialize MCP message from JSON
    let deserializeMessage (json: string) =
        try
            let message = System.Text.Json.JsonSerializer.Deserialize<McpMessage>(json)
            Some message
        with _ ->
            None

    /// Connect to MCP server
    let connectToServer (config: McpConfig) = task {
        try
            if config.Verbose then
                printfn "Connecting to MCP server %s:%d..." config.Server config.Port
            
            let client = new TcpClient()
            let! _ = client.ConnectAsync(config.Server, config.Port)
            
            if config.Verbose then
                printfn "Connected to MCP server"
            
            return Some client
        with ex ->
            if config.Verbose then
                printfn "Failed to connect to MCP server: %s" ex.Message
            return None
    }

    /// Send message to MCP server
    let sendMessage (client: TcpClient) (message: McpMessage) = task {
        try
            let json = serializeMessage message
            let data = Encoding.UTF8.GetBytes(json)
            
            let stream = client.GetStream()
            do! stream.WriteAsync(data, 0, data.Length)
            
            return true
        with ex ->
            printfn "Failed to send message: %s" ex.Message
            return false
    }

    /// Receive message from MCP server (F# idiomatic recursion, no break/continue)
    let receiveMessage (client: TcpClient) : Task<McpMessage option> =
        let rec readLoop (stream: System.IO.Stream) (response: string) : Task<McpMessage option> = task {
            let buffer = Array.zeroCreate<byte> 4096
            let! bytesRead = stream.ReadAsync(buffer, 0, buffer.Length)
            if bytesRead = 0 then
                // End of stream
                return None
            else
                let chunk = Encoding.UTF8.GetString(buffer, 0, bytesRead)
                let response = response + chunk
                if response.Contains("\n") then
                    let lines = response.Split('\n')
                    if lines.Length > 0 then
                        let messageJson = lines.[0]
                        match deserializeMessage messageJson with
                        | Some message -> return Some message
                        | None ->
                            // Try to read more, skipping the first line
                            let newResponse = String.Join("\n", lines.[1..])
                            return! readLoop stream newResponse
                    else
                        return! readLoop stream response
                elif response.Length > 10000 then
                    printfn "Response too long, possible infinite loop"
                    return None
                else
                    return! readLoop stream response
        }
        let stream = client.GetStream()
        readLoop stream ""

    /// Execute MCP command
    let executeCommand (config: McpConfig) (command: string) = task {
        try
            let! clientOpt = connectToServer config
            match clientOpt with
            | None -> return 1
            | Some client ->
                use client = client
                // Create command message
                let params' = Map.ofList [
                    "command", box command
                    "protocol", box config.Protocol
                ]
                let message = createMessage "execute" params' (Guid.NewGuid().ToString())
                if config.Verbose then
                    printfn "Sending command: %s" command
                let! sent = sendMessage client message
                if not sent then
                    return 1
                else
                    // Receive response
                    let! responseOpt = receiveMessage client
                    match responseOpt with
                    | None -> 
                        printfn "No response received from server"
                        return 1
                    | Some response ->
                        if config.Verbose then
                            printfn "Received response: %A" response
                        match response.Error with
                        | Some error ->
                            printfn "Error: %s" error
                            return 1
                        | None ->
                            match response.Result with
                            | Some result ->
                                printfn "Result: %A" result
                                return 0
                            | None ->
                                printfn "No result in response"
                                return 1
        with ex ->
            printfn "Error executing command: %s" ex.Message
            return 1
    }

    /// List available MCP methods
    let listMethods (config: McpConfig) = task {
        try
            let! clientOpt = connectToServer config
            match clientOpt with
            | None -> return 1
            | Some client ->
                use client = client
                let params' = Map.ofList [
                    "protocol", box config.Protocol
                ]
                let message = createMessage "listMethods" params' (Guid.NewGuid().ToString())
                if config.Verbose then
                    printfn "Requesting available methods..."
                let! sent = sendMessage client message
                if not sent then
                    return 1
                else
                    let! responseOpt = receiveMessage client
                    match responseOpt with
                    | None -> 
                        printfn "No response received from server"
                        return 1
                    | Some response ->
                        match response.Error with
                        | Some error ->
                            printfn "Error: %s" error
                            return 1
                        | None ->
                            match response.Result with
                            | Some result ->
                                printfn "Available methods: %A" result
                                return 0
                            | None ->
                                printfn "No methods list in response"
                                return 1
        with ex ->
            printfn "Error listing methods: %s" ex.Message
            return 1
    }

    /// Test MCP connection
    let testConnection (config: McpConfig) = task {
        try
            let! clientOpt = connectToServer config
            match clientOpt with
            | None -> 
                printfn "Connection test failed"
                return 1
            | Some client ->
                use client = client
                printfn "Connection test successful"
                return 0
        with ex ->
            printfn "Connection test error: %s" ex.Message
            return 1
    }

    /// Main MCP client execution function
    let run_main (args: McpArgs list) : Task<int> = 
        task {
            try
                let config = parseArgs args
                
                if config.Verbose then
                    printfn "MCP configuration: %A" config
                
                // Execute based on command
                match config.Command with
                | Some "list" -> 
                    return! listMethods config
                | Some "test" -> 
                    return! testConnection config
                | Some command -> 
                    return! executeCommand config command
                | None -> 
                    printfn "No command specified. Use 'list' to see available methods or 'test' to test connection."
                    printfn "Usage: samay mcp --command <method>"
                    return 1
                        
            with ex ->
                printfn "Error in MCP client execution: %s" ex.Message
                return 1
        }
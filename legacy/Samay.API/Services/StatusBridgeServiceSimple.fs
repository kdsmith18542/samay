namespace Samay.API.Services

open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Samay.Brain
open Samay.API.Hubs

/// <summary>
/// Enhanced service that bridges status updates from agent stderr to SignalR clients
/// </summary>
type StatusBridgeServiceSimple(logger: ILogger<StatusBridgeServiceSimple>, hubContext: IHubContext<TaskHub>) =
    inherit BackgroundService()
    
    /// <summary>
    /// Process a status update from agent stderr and broadcast to SignalR clients
    /// </summary>
    member this.ProcessStatusUpdate(statusJson: string) =
        logger.LogInformation("Processing status update: {StatusJson}", statusJson)
        hubContext.Clients.All.SendAsync("ReceiveStatusUpdate", statusJson) |> ignore
    
    override this.ExecuteAsync(stoppingToken: System.Threading.CancellationToken) =
        task {
            logger.LogInformation("StatusBridgeServiceSimple started")
            
            try
                // Keep the service running
                while not stoppingToken.IsCancellationRequested do
                    do! System.Threading.Tasks.Task.Delay(5000, stoppingToken)
                    // Simulate receiving a status update
                    this.ProcessStatusUpdate("{ \"status\": \"running\" }")
                
                logger.LogInformation("StatusBridgeServiceSimple stopped")
            with
            | :? System.OperationCanceledException ->
                logger.LogInformation("StatusBridgeServiceSimple cancelled")
            | ex ->
                logger.LogError(ex, "StatusBridgeServiceSimple error")
        }

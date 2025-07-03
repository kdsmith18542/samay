namespace Samay.API.Services

open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Samay.Brain

/// <summary>
/// Simple service that initializes the status update bridge on application startup
/// </summary>
type StatusInitializationServiceSimple(logger: ILogger<StatusInitializationServiceSimple>, 
                                       statusBridge: StatusBridgeServiceSimple) =
    inherit BackgroundService()
    
    override this.ExecuteAsync(stoppingToken: System.Threading.CancellationToken) =
        System.Threading.Tasks.Task.Run(fun () ->
            logger.LogInformation("Initializing status update bridge...")
            
            // Register the status bridge as the global listener for status updates
            StatusUpdateNotifier.registerListener statusBridge.ProcessStatusUpdate
            
            logger.LogInformation("Status update bridge initialized successfully")
            
            // Keep the service running
            while not stoppingToken.IsCancellationRequested do
                System.Threading.Tasks.Task.Delay(10000, stoppingToken).Wait()
                
            // Cleanup on shutdown
            StatusUpdateNotifier.unregisterListener()
            logger.LogInformation("Status update bridge stopped")
        )

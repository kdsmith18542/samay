namespace Samay.API

open System
open System.IO
open Microsoft.AspNetCore.Hosting
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Serilog
open Serilog.Events
open Serilog.Sinks.SystemConsole.Themes

module Program =
    [<EntryPoint>]
    let main args =
        // Configure Serilog for logging
        Log.Logger <-
            LoggerConfiguration()
                .MinimumLevel.Debug()
                .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
                .Enrich.FromLogContext()
                .WriteTo.Console(outputTemplate = "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {NewLine}{Exception}", theme = AnsiConsoleTheme.Code)
                .WriteTo.File(
                    Path.Combine("logs", "samay-.log"),
                    rollingInterval = RollingInterval.Day,
                    fileSizeLimitBytes = 10_000_000L,
                    rollOnFileSizeLimit = true,
                    shared = true,
                    flushToDiskInterval = TimeSpan.FromSeconds(1),
                    outputTemplate = "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
                .CreateLogger()
        
        try
            try
                Log.Information("Starting Samay API...")
                // Record startup time
                Samay.API.Startup.StartupTime <- DateTimeOffset.UtcNow
                Log.Information("Samay API startup time recorded: {StartupTime}", Samay.API.Startup.StartupTime)
                
                // Create the host builder
                let hostBuilder =
                    Host.CreateDefaultBuilder(args)
                        .UseSerilog() // Add Serilog to the host builder
                        .ConfigureWebHostDefaults(fun webBuilder ->
                            webBuilder
                                .UseStartup<Samay.API.Startup>()
                                .UseUrls([|"http://localhost:5000"|])
                                |> ignore
                            )
                // Build and run the host
                let host = hostBuilder.Build()
                Log.Information("Samay API starting on http://localhost:5000")
                // Run the host
                host.Run()
                Log.Information("Samay API stopped")
                0
            with ex ->
                Log.Fatal(ex, "Host terminated unexpectedly")
                1
        finally
            Log.CloseAndFlush()

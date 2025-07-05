namespace Samay.API

open System
open System.IO
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Microsoft.OpenApi.Models
open Microsoft.AspNetCore.Mvc.Versioning
open Microsoft.AspNetCore.Mvc.ApiExplorer
open NWebsec.AspNetCore.Middleware
open Giraffe
open Serilog

open HealthChecks.UI.Client
open Microsoft.AspNetCore.Diagnostics.HealthChecks
open Microsoft.AspNetCore.Mvc
open Microsoft.AspNetCore.SignalR
open Samay.API.Hubs
open Samay.API.DependencyInjection

/// <summary>
/// Configures the application's services and request pipeline
/// This API serves as the backend for the Samay VS Code extension,
/// providing real-time AI developer assistance through REST endpoints and SignalR hubs
/// </summary>
type Startup(configuration: IConfiguration) =
    /// <summary>
    /// Static field to track application startup time
    /// </summary>
    static member val StartupTime: DateTimeOffset = DateTimeOffset.UtcNow with get, set
    
    /// <summary>
    /// Gets the application uptime since startup
    /// </summary>
    static member GetUptime() : TimeSpan =
        DateTimeOffset.UtcNow - Startup.StartupTime
    
    /// <summary>
    /// Gets the application configuration
    /// </summary>
    member val Configuration: IConfiguration = configuration
    
    /// <summary>
    /// Configures the application's services
    /// </summary>
    member _.ConfigureServices(services: IServiceCollection) =
        // Configure services using our dependency injection module
        let _ = DependencyInjection.configureServices services configuration
        
        // Ensure health checks are registered (explicit registration to fix startup issue)
        let _ = services.AddHealthChecks()
        
        // Add API versioning
        let _ = services.AddApiVersioning(fun options ->
            options.ReportApiVersions <- true
            options.AssumeDefaultVersionWhenUnspecified <- true
            options.DefaultApiVersion <- ApiVersion.Default
        )
        
        // Add versioned API explorer
        let _ = services.AddVersionedApiExplorer(fun options ->
            options.GroupNameFormat <- "'v'VVV"
            options.SubstituteApiVersionInUrl <- true
        )
        
        // Add response compression
        let _ = services.AddResponseCompression(fun options ->
            options.EnableForHttps <- true
            let _ = options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>()
            let _ = options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>()
            ()
        )
        
        // Configure compression provider options
        let _ = services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(fun (options: Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions) ->
            options.Level <- System.IO.Compression.CompressionLevel.Optimal
        )
        
        let _ = services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(fun (options: Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions) ->
            options.Level <- System.IO.Compression.CompressionLevel.Optimal
        )
        
        // Add CORS policy for VS Code extension and development
        let _ = services.AddCors(Action<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>(fun options ->
            options.AddDefaultPolicy(Action<Microsoft.AspNetCore.Cors.Infrastructure.CorsPolicyBuilder>(fun builder ->
                builder
                    .WithOrigins(
                        "vscode-webview://*",     // VS Code webviews
                        "http://localhost:5000",  // API (HTTP)
                        "http://localhost:5001",  // API (HTTP alt port)
                        "https://localhost:5001", // API (HTTPS)
                        "http://localhost:*",     // Local development
                        "https://localhost:*"     // Local development (HTTPS)
                    )
                    .SetIsOriginAllowedToAllowWildcardSubdomains()
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials()
                |> ignore
            ))
        ))
        
        // Add SignalR
        let signalRBuilder = services.AddSignalR(fun options ->
            options.EnableDetailedErrors <- true
            options.ClientTimeoutInterval <- TimeSpan.FromMinutes(2)
            options.KeepAliveInterval <- TimeSpan.FromSeconds(15)
            options.HandshakeTimeout <- TimeSpan.FromSeconds(15)
        )
        let _ = signalRBuilder.AddMessagePackProtocol()
        let _ = signalRBuilder.AddJsonProtocol(fun options ->
            options.PayloadSerializerOptions.PropertyNamingPolicy <- null // Use PascalCase
        )
        
        // Add response caching
        let _ = services.AddResponseCaching(fun options ->
            options.MaximumBodySize <- 1024L * 1024L * 100L // 100 MB
            options.SizeLimit <- 1024L * 1024L * 100L      // 100 MB
            options.UseCaseSensitivePaths <- false
        )
        
        // Add memory cache
        let _ = services.AddMemoryCache(fun options ->
            options.SizeLimit <- Nullable<int64>(1024L * 1024L * 100L) // 100 MB
            options.CompactionPercentage <- 0.2
            options.ExpirationScanFrequency <- TimeSpan.FromMinutes(1)
        )
        
        // Add HTTP context accessor
        let _ = services.AddHttpContextAccessor()
        
        // Add Giraffe
        let _ = services.AddGiraffe()
        
        // Return unit to indicate completion
        ()
    
    /// <summary>
    /// Configures the HTTP request pipeline
    /// </summary>
    member _.Configure(app: IApplicationBuilder, env: IWebHostEnvironment, logger: ILogger<Startup>) =
        logger.LogInformation("Configuring application for {Environment} environment", env.EnvironmentName)

        if env.IsDevelopment() then
            let _ = app.UseDeveloperExceptionPage()
            let _ = app.UseSwagger()
            let _ = app.UseSwaggerUI(fun c ->
                c.SwaggerEndpoint("/swagger/v1/swagger.json", "Samay API v1")
                c.RoutePrefix <- "swagger"
                c.DocumentTitle <- "Samay API Documentation"
                c.DisplayRequestDuration()
            )
            ()
        else
            let _ = app.UseExceptionHandler("/error")
            let _ = app.UseHsts()
            ()

        let _ = app.UseHttpsRedirection()
        let _ = app.UseHsts()
        let _ = app.UseXContentTypeOptions()
        let _ = app.UseReferrerPolicy(fun options -> options.StrictOriginWhenCrossOrigin() |> ignore)
        let _ = app.UseXfo(fun options -> options.Deny() |> ignore)
        let _ = app.UseCsp(fun options ->
            options.DefaultSources(fun src -> src.Self() |> ignore) |> ignore
            options.ScriptSources(fun src ->
                src.Self()
                    .UnsafeEval()
                    .UnsafeInline()
                |> ignore
            ) |> ignore
            options.StyleSources(fun src ->
                src.Self()
                    .UnsafeInline()
                |> ignore
            ) |> ignore
            options.ImageSources(fun src -> src.Self() |> ignore) |> ignore
            options.FontSources(fun src -> src.Self() |> ignore) |> ignore
        )

        let _ = app.UseResponseCompression()
        let _ = app.UseResponseCaching()
        let _ = app.UseRouting()
        let _ = app.UseCors()
        let _ = app.UseAuthentication()
        let _ = app.UseAuthorization()

        // Re-enable health checks endpoints
        let _ = app.UseHealthChecks("/health")
        let _ = app.UseHealthChecks("/health/database")
        let _ = app.UseHealthChecks("/health/task-engine")
        let _ = app.UseHealthChecks("/health/rule-engine")
        let _ = app.UseHealthChecks("/health/brain")
        let _ = app.UseHealthChecks("/health/agent")

        let _ = app.UseEndpoints(fun endpoints ->
            let _ = endpoints.MapHub<TaskHub>("/hubs/tasks")
            let _ = endpoints.MapControllers()
            ()
        )

        // Static files only (no SPA hosting)
        let _ = app.UseStaticFiles()

        let _ = app.UseSerilogRequestLogging(fun options ->
            options.EnrichDiagnosticContext <- Action<IDiagnosticContext, HttpContext>(fun diagnosticContext httpContext ->
                diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value)
                diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme)
                diagnosticContext.Set("UserAgent", httpContext.Request.Headers.["User-Agent"].ToString())
                diagnosticContext.Set("RemoteIpAddress", httpContext.Connection.RemoteIpAddress)
            )
        )

        let _ = app.UseGiraffeErrorHandler(fun ex _ ->
            logger.LogError(ex, "An unhandled exception has occurred while executing the request")
            setStatusCode StatusCodes.Status500InternalServerError
            >=> json {| error = "An unexpected error occurred. Please try again later." |}
        )

        logger.LogInformation("Application configuration complete")
        ()

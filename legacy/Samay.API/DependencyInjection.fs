namespace Samay.API

open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.SignalR
open Microsoft.AspNetCore.Mvc
open Microsoft.AspNetCore.Mvc.Versioning
open Microsoft.OpenApi.Models
open System.Text.Json
open System.Text.Json.Serialization
open Microsoft.Extensions.Diagnostics.HealthChecks
open Samay.API
open Serilog
open System
open System.Collections.Generic
open Samay.Brain
open Samay.API.Services
open Samay.API.Hubs

/// <summary>
/// Extension methods for configuring services and the application pipeline
/// </summary>
module DependencyInjection =
    /// <summary>
    /// Configures services for the application
    /// </summary>
    let configureServices (services: IServiceCollection) (configuration: IConfiguration) =
        // Logging
        let _ = services.AddLogging(fun logging ->
            let _ = logging.ClearProviders()
            let _ = logging.AddSerilog(dispose = true)
            let _ = logging.AddConsole()
            let _ = logging.AddDebug()
            let _ = logging.AddFilter("Microsoft", LogLevel.Warning)
            let _ = logging.AddFilter("System", LogLevel.Warning)
            let _ = logging.SetMinimumLevel(LogLevel.Information)
            ()
        )
        
        // SignalR
        let _ = services.AddSignalR(fun options ->
            options.EnableDetailedErrors <- true
            options.ClientTimeoutInterval <- TimeSpan.FromMinutes(2)
            options.KeepAliveInterval <- TimeSpan.FromSeconds(15)
        )

        // Register SignalR hubs
        let _ = services.AddSignalR()
        let _ = services.AddSingleton<TaskHub>()

        // Controllers with basic JSON configuration
        let _ = services.AddControllers(fun options ->
            options.RespectBrowserAcceptHeader <- true
            options.ReturnHttpNotAcceptable <- true
        )
        let _ = services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(fun (options: Microsoft.AspNetCore.Mvc.JsonOptions) ->
            options.JsonSerializerOptions.PropertyNamingPolicy <- null
            options.JsonSerializerOptions.WriteIndented <- true
            options.JsonSerializerOptions.Converters.Add(FSharpDiscriminatedUnionConverter<Samay.Brain.Shared.ActionType>())
            options.JsonSerializerOptions.Converters.Add(ActionConverter())
            options.JsonSerializerOptions.Converters.Add(JsonResultConverter())
            options.JsonSerializerOptions.PropertyNamingPolicy <- System.Text.Json.JsonNamingPolicy.CamelCase
        )

        // Authentication and Authorization
        let _ = services.AddAuthentication()
        let _ = services.AddAuthorization()

        // API Versioning
        let _ = services.AddApiVersioning(fun options ->
            options.DefaultApiVersion <- ApiVersion(1, 0)
            options.AssumeDefaultVersionWhenUnspecified <- true
            options.ApiVersionReader <- ApiVersionReader.Combine(
                QueryStringApiVersionReader("version"),
                HeaderApiVersionReader("X-API-Version")
            )
        )
        
        let _ = services.AddVersionedApiExplorer(fun options ->
            options.GroupNameFormat <- "'v'VVV"
            options.SubstituteApiVersionInUrl <- true
        )

        // Swagger/OpenAPI
        let _ = services.AddSwaggerGen(fun c ->
            let info = OpenApiInfo()
            info.Title <- "Samay API"
            info.Version <- "v1"
            info.Description <- "API for Samay - A modular, local-first AI development platform"
            c.SwaggerDoc("v1", info)
            
            let secScheme = OpenApiSecurityScheme()
            secScheme.Name <- "Authorization"
            secScheme.Type <- SecuritySchemeType.Http
            secScheme.Scheme <- "bearer"
            secScheme.BearerFormat <- "JWT"
            secScheme.Description <- "Enter JWT Bearer token"
            c.AddSecurityDefinition("Bearer", secScheme)
            
            let secReq = OpenApiSecurityRequirement()
            let secRef = OpenApiSecurityScheme(Reference = OpenApiReference(Type = ReferenceType.SecurityScheme, Id = "Bearer"))
            secReq.Add(secRef, new List<string>())
            c.AddSecurityRequirement(secReq)
        )

        // Health Checks with custom checks for autonomous agent monitoring
        let healthChecksBuilder = services.AddHealthChecks()
        let _ = healthChecksBuilder.AddCheck<HealthCheck>("self", HealthStatus.Healthy, [| "self"; "api" |])
        let _ = healthChecksBuilder.AddCheck<DatabaseHealthCheck>("database", HealthStatus.Healthy, [| "database" |])
        let _ = healthChecksBuilder.AddCheck<TaskEngineHealthCheck>("task-engine", HealthStatus.Healthy, [| "task-engine" |])
        let _ = healthChecksBuilder.AddCheck<RuleEngineHealthCheck>("rule-engine", HealthStatus.Healthy, [| "rule-engine" |])
        
        // Register task and rule engines for health checks
        let _ = services.AddSingleton<TaskEngine>()
        let _ = services.AddSingleton<RuleEngine<obj>>()
        
        // Register status bridge service for real-time agent monitoring (simple version)
        let _ = services.AddHostedService<StatusBridgeServiceSimple>()
        let _ = services.AddSingleton<StatusBridgeServiceSimple>()
        let _ = services.AddHostedService<StatusInitializationServiceSimple>()

        // CORS
        let _ = services.AddCors(fun options ->
            options.AddDefaultPolicy(Action<Microsoft.AspNetCore.Cors.Infrastructure.CorsPolicyBuilder>(fun builder ->
                let _ = builder.AllowAnyOrigin()
                let _ = builder.AllowAnyMethod()
                let _ = builder.AllowAnyHeader()
                ()
            ))
        )

        // HTTP Services
        let _ = services.AddHttpContextAccessor()
        let _ = services.AddResponseCaching()
        let _ = services.AddMemoryCache()
        
        // Register AppConfig as a singleton
        let appConfig = Samay.Brain.Config.load()
        let _ = services.AddSingleton<Samay.Brain.Config.AppConfig>(appConfig)
        
        services
    
    /// <summary>
    /// Configures the host with default settings
    /// </summary>
    let configureHost (host: IHostBuilder) =
        host.ConfigureLogging(Action<HostBuilderContext, ILoggingBuilder>(fun (context: HostBuilderContext) (logging: ILoggingBuilder) ->
            let _ = logging.AddConfiguration(context.Configuration.GetSection("Logging"))
            let _ = logging.AddConsole()
            let _ = logging.AddDebug()
            let _ = logging.AddEventSourceLogger()
            
            if context.HostingEnvironment.IsDevelopment() then
                let _ = logging.AddFilter("Microsoft", LogLevel.Debug)
                let _ = logging.AddFilter("System", LogLevel.Information)
                ()
            else
                let _ = logging.AddFilter("Microsoft", LogLevel.Warning)
                let _ = logging.AddFilter("System", LogLevel.Warning)
                ()
        ))
        |> ignore
        host

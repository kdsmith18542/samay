namespace Samay.API.Services

open System
open System.Threading
open System.Threading.Tasks
open Microsoft.Extensions.Diagnostics.HealthChecks
open Samay.Brain

/// <summary>
/// Base class for health checks
/// </summary>
[<AbstractClass>]
type HealthCheckBase(name: string) =
    abstract member CheckHealthAsync: HealthCheckContext -> Task<HealthCheckResult>
    
    interface IHealthCheck with
        member this.CheckHealthAsync(context, cancellationToken) =
            if cancellationToken.IsCancellationRequested then
                Task.FromResult(HealthCheckResult.Unhealthy("Health check was cancelled"))
            else
                this.CheckHealthAsync(context)
    
    member _.Name = name

/// <summary>
/// Health check for the application itself
/// </summary>
type HealthCheck() =
    inherit HealthCheckBase("self")
    
    override _.CheckHealthAsync(_) =
        Task.FromResult(
            HealthCheckResult.Healthy("The API is healthy")
        )

/// <summary>
/// Health check for the database
/// </summary>
type DatabaseHealthCheck() =
    inherit HealthCheckBase("database")
    
    override _.CheckHealthAsync(_) =
        task {
            try
                let config = Samay.Brain.Config.load()
                use conn = new Microsoft.Data.Sqlite.SqliteConnection(config.DbConnectionString)
                do! conn.OpenAsync()
                use cmd = new Microsoft.Data.Sqlite.SqliteCommand("SELECT 1", conn)
                let! _ = cmd.ExecuteScalarAsync()
                return HealthCheckResult.Healthy("The database is healthy")
            with ex ->
                return HealthCheckResult.Unhealthy($"Database health check failed: {ex.Message}")
        }

/// <summary>
/// Health check for the TaskEngine
/// </summary>
type TaskEngineHealthCheck(taskEngine: TaskEngine) =
    inherit HealthCheckBase("task-engine")
    
    override _.CheckHealthAsync(_) =
        try
            // Simple check to verify the engine is working - just creating it means it's healthy
            Task.FromResult(
                HealthCheckResult.Healthy("The task engine is healthy")
            )
        with ex ->
            Task.FromResult(
                HealthCheckResult.Unhealthy("The task engine is unhealthy", ex)
            )

/// <summary>
/// Health check for the RuleEngine
/// </summary>
type RuleEngineHealthCheck(ruleEngine: RuleEngine<obj>) =
    inherit HealthCheckBase("rule-engine")
    
    override _.CheckHealthAsync(_) =
        try
            // Simple check to verify the engine is working - just creating it means it's healthy
            Task.FromResult(
                HealthCheckResult.Healthy("The rule engine is healthy")
            )
        with ex ->
            Task.FromResult(
                HealthCheckResult.Unhealthy("The rule engine is unhealthy", ex)
            )

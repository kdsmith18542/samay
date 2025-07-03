namespace Samay.API.Models

open System

type HealthCheckServiceStatus = {
    Name: string
    Status: string
}

type HealthCheckResponse = {
    Status: string
    Timestamp: DateTimeOffset
    Version: string
    Services: HealthCheckServiceStatus array
} 
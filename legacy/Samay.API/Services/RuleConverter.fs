namespace Samay.API.Services

open System
open Samay.Brain
open Samay.API.Models

/// Provides conversion functions between Brain and API rule models.
module RuleConverter =

    /// Converts a Brain.Rule to an API.Models.Rule.
    let toApiRule (brainRule: Samay.Brain.Rule<obj>) : Rule = 
        {
            Id = brainRule.Id
            Name = brainRule.Name
            Description = brainRule.Description
            Severity = 
                match brainRule.Severity with
                | Samay.Brain.RuleSeverity.Info -> Samay.API.Models.RuleSeverity.Info
                | Samay.Brain.RuleSeverity.Warning -> Samay.API.Models.RuleSeverity.Warning
                | Samay.Brain.RuleSeverity.Error -> Samay.API.Models.RuleSeverity.Error
                | Samay.Brain.RuleSeverity.Critical -> Samay.API.Models.RuleSeverity.Critical
                | _ -> Samay.API.Models.RuleSeverity.Info // Default to Info for unknown values
            CreatedAt = System.DateTimeOffset.UtcNow
            UpdatedAt = System.DateTimeOffset.UtcNow
            IsActive = true
            Tags = []
            RuleType = "unknown"
            Expression = ""
            ErrorMessage = brainRule.Message None
            WarningMessage = None
            Metadata = None
        }

    /// Converts a Brain.RuleEvaluationResult to an API.Models.RuleEvaluationResult.
    let toApiEvaluationResult (brainResult: Samay.Brain.RuleEvaluationResult) : Samay.API.Models.RuleEvaluationResult = 
        {
            RuleId = brainResult.RuleId
            RuleName = brainResult.RuleName
            IsSuccess = brainResult.IsSuccess
            Message = brainResult.Message
            Severity = 
                match brainResult.Severity with
                | Samay.Brain.RuleSeverity.Info -> Samay.API.Models.RuleSeverity.Info
                | Samay.Brain.RuleSeverity.Warning -> Samay.API.Models.RuleSeverity.Warning
                | Samay.Brain.RuleSeverity.Error -> Samay.API.Models.RuleSeverity.Error
                | Samay.Brain.RuleSeverity.Critical -> Samay.API.Models.RuleSeverity.Critical
                | _ -> Samay.API.Models.RuleSeverity.Info // Default to Info for unknown values
            Timestamp = brainResult.Timestamp
            Context = brainResult.Context
            Details = None
        } 
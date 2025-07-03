namespace Samay.API.Models

open System
open System.Text.Json.Serialization

/// Severity level of a rule
type RuleSeverity =
    | Info = 0
    | Warning = 1
    | Error = 2
    | Critical = 3

/// Represents a validation rule in the system
type Rule = {
    /// Unique identifier for the rule
    Id: string
    
    /// Human-readable name of the rule
    Name: string
    
    /// Detailed description of the rule
    Description: string
    
    /// Severity level of the rule
    Severity: RuleSeverity
    
    /// When the rule was created
    CreatedAt: DateTimeOffset
    
    /// When the rule was last updated
    UpdatedAt: DateTimeOffset
    
    /// Whether the rule is currently active
    IsActive: bool
    
    /// Tags for categorizing the rule
    Tags: string list
    
    /// The type of the rule (e.g., "validation", "business-rule")
    RuleType: string
    
    /// The expression or condition that defines the rule
    Expression: string
    
    /// Error message to display when the rule fails
    ErrorMessage: string option
    
    /// Warning message to display when the rule generates a warning
    WarningMessage: string option
    
    /// Additional metadata for the rule
    Metadata: Map<string, obj> option
}

/// Request model for creating a new rule
type CreateRuleRequest = {
    /// Human-readable name of the rule
    Name: string
    
    /// Detailed description of the rule
    Description: string
    
    /// Severity level of the rule
    Severity: RuleSeverity
    
    /// Whether the rule should be active
    IsActive: bool option
    
    /// Tags for categorizing the rule
    Tags: string list option
    
    /// The type of the rule
    RuleType: string
    
    /// The expression or condition that defines the rule
    Expression: string
    
    /// Error message to display when the rule fails
    ErrorMessage: string option
    
    /// Warning message to display when the rule generates a warning
    WarningMessage: string option
    
    /// Additional metadata for the rule
    Metadata: Map<string, obj> option
}

/// Request model for updating a rule
type UpdateRuleRequest = {
    /// New name for the rule
    Name: string option
    
    /// New description for the rule
    Description: string option
    
    /// New severity level for the rule
    Severity: RuleSeverity option
    
    /// Whether the rule should be active
    IsActive: bool option
    
    /// New tags for the rule
    Tags: string list option
    
    /// New type for the rule
    RuleType: string option
    
    /// New expression for the rule
    Expression: string option
    
    /// New error message for the rule
    ErrorMessage: string option
    
    /// New warning message for the rule
    WarningMessage: string option
    
    /// New metadata for the rule
    Metadata: Map<string, obj> option
}

/// Represents the result of evaluating a rule against a context
type RuleEvaluationResult = {
    /// ID of the rule that was evaluated
    RuleId: string
    
    /// Name of the rule that was evaluated
    RuleName: string
    
    /// Whether the rule evaluation was successful
    IsSuccess: bool
    
    /// Message describing the result of the evaluation
    Message: string option
    
    /// Severity of the rule
    Severity: RuleSeverity
    
    /// When the evaluation occurred
    Timestamp: DateTimeOffset
    
    /// The context that was evaluated
    Context: obj option
    
    /// Any additional details about the evaluation
    Details: Map<string, obj> option
}

/// Request model for evaluating rules
type EvaluateRulesRequest = {
    /// Context to evaluate the rules against
    Context: obj
    
    /// Optional list of rule IDs to evaluate (if not provided, all active rules will be evaluated)
    RuleIds: string list option
    
    /// Whether to include successful evaluations in the results
    IncludeSuccesses: bool option
    
    /// Whether to include warning evaluations in the results
    IncludeWarnings: bool option
    
    /// Whether to include information evaluations in the results
    IncludeInfo: bool option
}

/// Response model for rule evaluation
type EvaluateRulesResponse = {
    /// Whether all rules passed successfully
    IsValid: bool
    
    /// List of evaluation results
    Results: RuleEvaluationResult list
    
    /// Summary of the evaluation results
    Summary: Map<string, int>
    
    /// When the evaluation was performed
    Timestamp: DateTimeOffset
}

/// Request model for validating data against rules
type ValidateDataRequest = {
    /// The data to validate
    Data: obj
    
    /// Optional list of rule IDs to use for validation (if not provided, all active rules will be used)
    RuleIds: string list option
    
    /// Whether to throw an exception if validation fails
    ThrowOnFailure: bool option
}

/// Response model for data validation
type ValidateDataResponse = {
    /// Whether the data is valid according to the rules
    IsValid: bool
    
    /// List of validation errors
    Errors: string list
    
    /// List of validation warnings
    Warnings: string list
    
    /// List of information messages
    Info: string list
    
    /// When the validation was performed
    Timestamp: DateTimeOffset
}

/// DTO for rule data transfer
type RuleDto = {
    /// Unique identifier for the rule
    Id: string
    
    /// Human-readable name of the rule
    Name: string
    
    /// Detailed description of the rule
    Description: string
    
    /// Severity level as string (for JSON serialization)
    Severity: string
    
    /// The expression or condition that defines the rule
    Expression: string
    
    /// Whether the rule is currently active
    IsActive: bool
    
    /// Tags for categorizing the rule
    Tags: string[]
    
    /// When the rule was created
    CreatedAt: DateTimeOffset option
    
    /// When the rule was last updated
    UpdatedAt: DateTimeOffset option
}

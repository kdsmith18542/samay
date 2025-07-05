namespace Samay.Brain

open System
open System.Collections.Concurrent

/// Represents the result of a rule evaluation
type RuleResult =
    | Success
    | Fail of string
    | Warning of string

/// Represents the severity of a rule
type RuleSeverity =
    | Info = 0
    | Warning = 1
    | Error = 2
    | Critical = 3

/// Represents a rule that can be evaluated
type Rule<'TContext> = {
    Id: string
    Name: string
    Description: string
    Severity: RuleSeverity
    Condition: 'TContext -> bool
    Message: 'TContext -> string option
    Dependencies: string list
}

/// Represents the result of evaluating a rule
type RuleEvaluationResult = {
    RuleId: string
    RuleName: string
    IsSuccess: bool
    Message: string option
    Severity: RuleSeverity
    Timestamp: DateTimeOffset
    Context: obj option
}

/// Rule engine that evaluates rules against a context
type RuleEngine<'TContext>() =
    let rules = ConcurrentDictionary<string, Rule<'TContext>>()
    let evaluationHistory = ConcurrentQueue<RuleEvaluationResult>()
    
    /// Registers a new rule with the engine
    member _.RegisterRule(rule: Rule<'TContext>) =
        rules.AddOrUpdate(rule.Id, rule, fun _ _ -> rule) |> ignore
    
    /// Registers multiple rules with the engine
    member _.RegisterRules(rulesToRegister: Rule<'TContext> seq) =
        for rule in rulesToRegister do
            rules.AddOrUpdate(rule.Id, rule, fun _ _ -> rule) |> ignore
    
    /// Evaluates a single rule against a context
    member _.EvaluateRule(ruleId: string, context: 'TContext) : RuleEvaluationResult =
        match rules.TryGetValue(ruleId) with
        | true, rule ->
            let result = 
                try
                    if rule.Condition(context) then
                        Success
                    else
                        Fail (rule.Message context |> Option.defaultValue "Rule condition failed")
                with ex ->
                    Fail $"Error evaluating rule {rule.Id}: {ex.Message}"
            
            let evalResult = {
                RuleId = rule.Id
                RuleName = rule.Name
                IsSuccess = match result with Success -> true | _ -> false
                Message = match result with 
                          | Success -> None 
                          | Fail msg -> Some msg 
                          | Warning msg -> Some msg
                Severity = rule.Severity
                Timestamp = DateTimeOffset.UtcNow
                Context = Some (box context)
            }
            
            evaluationHistory.Enqueue(evalResult)
            evalResult
            
        | false, _ ->
            // Return a proper error result instead of throwing an exception
            let errorResult = {
                RuleId = ruleId
                RuleName = "Unknown Rule"
                IsSuccess = false
                Message = Some $"Rule with ID {ruleId} not found"
                Severity = RuleSeverity.Error
                Timestamp = DateTimeOffset.UtcNow
                Context = Some (box context)
            }
            evaluationHistory.Enqueue(errorResult)
            errorResult
    
    /// Evaluates all rules against a context
    member this.EvaluateAll(context: 'TContext) : RuleEvaluationResult list =
        let ruleIds = rules.Values |> Seq.map (fun rule -> rule.Id) |> Seq.toList
        let ruleMap = rules.Values |> Seq.map (fun rule -> rule.Id, rule) |> Map.ofSeq

        let rec evaluateDependencies (ruleId: string) (visited: Set<string>) (results: Map<string, RuleEvaluationResult>) =
            if visited.Contains(ruleId) then
                results
            else
                let visited = visited.Add(ruleId)
                let rule = ruleMap.[ruleId]
                let results = 
                    rule.Dependencies
                    |> List.fold (fun acc depId -> evaluateDependencies depId visited acc) results
                
                if results.ContainsKey(ruleId) then
                    results
                else
                    let result = this.EvaluateRule(ruleId, context)
                    results.Add(ruleId, result)

        let finalResults = 
            ruleIds
            |> List.fold (fun acc ruleId -> evaluateDependencies ruleId Set.empty acc) Map.empty
            |> Map.values
            |> Seq.toList

        finalResults
    
    /// Evaluates rules that match the specified predicate
    member this.EvaluateWhere(predicate: Rule<'TContext> -> bool, context: 'TContext) : RuleEvaluationResult list =
        rules.Values
        |> Seq.filter predicate
        |> Seq.map (fun rule -> this.EvaluateRule(rule.Id, context))
        |> Seq.toList
    
    /// Gets the evaluation history for a specific rule
    member _.GetRuleHistory(ruleId: string) : RuleEvaluationResult list =
        evaluationHistory
        |> Seq.filter (fun r -> r.RuleId = ruleId)
        |> Seq.toList
    
    /// Gets all evaluation history
    member _.GetAllHistory() : RuleEvaluationResult list =
        evaluationHistory |> Seq.toList
    
    /// Gets a rule by ID
    member _.GetRule(ruleId: string) : Rule<'TContext> option =
        match rules.TryGetValue(ruleId) with
        | true, rule -> Some rule
        | false, _ -> None
    
    /// Gets all rules
    member _.GetAllRules() : Rule<'TContext> list =
        rules.Values |> Seq.toList
    
    /// Adds a rule (alias for RegisterRule)
    member this.AddRule(rule: Rule<'TContext>) =
        this.RegisterRule(rule)
    
    /// Updates a rule (alias for RegisterRule since it overwrites)
    member this.UpdateRule(rule: Rule<'TContext>) =
        this.RegisterRule(rule)
    
    /// Removes a rule
    member _.RemoveRule(ruleId: string) =
        rules.TryRemove(ruleId) |> ignore
    
    /// Evaluates a rule (alias for EvaluateRule)
    member this.Evaluate(rule: Rule<'TContext>, context: 'TContext) : RuleEvaluationResult =
        this.EvaluateRule(rule.Id, context)

/// Module containing common rule definitions
[<RequireQualifiedAccess>]
module CommonRules =
    /// Creates a required field validation rule
    let requiredField (fieldName: string) (getField: 'TContext -> 'a option) =
        let id = $"required_{fieldName}"
        let name = $"{fieldName} is required"
        
        { Id = id
          Name = name
          Description = $"Validates that the {fieldName} field is not null or empty"
          Severity = RuleSeverity.Error
          Condition = fun ctx -> getField ctx |> Option.isSome
          Message = fun _ -> Some $"The {fieldName} field is required"
          Dependencies = [] }
    
    /// Creates a string length validation rule
    let stringLength (fieldName: string) minLength maxLength (getField: 'TContext -> string option) =
        let id = $"length_{fieldName}_{minLength}_{maxLength}"
        let name = $"{fieldName} length between {minLength} and {maxLength}"
        
        { Id = id
          Name = name
          Description = $"Validates that the {fieldName} field has a length between {minLength} and {maxLength}"
          Severity = RuleSeverity.Error
          Condition = fun ctx ->
              match getField ctx with
              | Some value -> value.Length >= minLength && value.Length <= maxLength
              | None -> false
          Message = fun _ -> 
              Some $"The {fieldName} field must be between {minLength} and {maxLength} characters long"
          Dependencies = [$"required_{fieldName}"] }
    
    /// Creates a numeric range validation rule
    let inRange (fieldName: string) minValue maxValue (getField: 'TContext -> 'a option) =
        let id = $"range_{fieldName}_{minValue}_{maxValue}"
        let name = $"{fieldName} between {minValue} and {maxValue}"
        
        { Id = id
          Name = name
          Description = $"Validates that the {fieldName} field is between {minValue} and {maxValue}"
          Severity = RuleSeverity.Error
          Condition = fun ctx ->
              match getField ctx with
              | Some value -> 
                  let v = Convert.ToDecimal(value)
                  v >= minValue && v <= maxValue
              | None -> false
          Message = fun _ -> 
              Some $"The {fieldName} field must be between {minValue} and {maxValue}"
          Dependencies = [$"required_{fieldName}"] }

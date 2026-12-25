namespace Samay.Brain.Tests

open System
open Xunit
open FsUnit.Xunit
open FsUnit.CustomMatchers
open Samay.Brain

module RuleEngineTests =
    // Sample context types for testing
    type UserRegistration = {
        Username: string option
        Email: string option
        Password: string option
        Age: int option
        TermsAccepted: bool
    }

    // Sample rules for user registration
    module UserRegistrationRules =
        open Samay.Brain.RuleEngine
        
        // Required field rules
        let usernameRequired = 
            CommonRules.requiredField "username" (fun (ctx: UserRegistration) -> ctx.Username)
            
        let emailRequired = 
            CommonRules.requiredField "email" (fun ctx -> ctx.Email)
            
        let passwordRequired = 
            CommonRules.requiredField "password" (fun ctx -> ctx.Password)
        
        // String length rules
        let usernameLength =
            CommonRules.stringLength "username" 3 20 (fun ctx -> ctx.Username)
            
        let passwordStrength =
            CommonRules.stringLength "password" 8 100 (fun ctx -> ctx.Password)
            
        // Custom rules
        let emailFormat =
            let isEmail (email: string) =
                let atIndex = email.IndexOf('@')
                atIndex > 0 && email.LastIndexOf('.') > atIndex
                
            { Id = "email_format"
              Name = "Valid email format"
              Description = "Validates that the email has a valid format"
              Severity = RuleSeverity.Error
              Condition = fun ctx -> 
                  match ctx.Email with
                  | Some email -> isEmail email
                  | None -> false
              Message = Some "The email address is not in a valid format"
              Dependencies = ["email_required"] }
            
        let ageRequirement =
            CommonRules.inRange "age" 13 120 (fun (ctx: UserRegistration) -> ctx.Age)
            
        let termsAccepted =
            { Id = "terms_accepted"
              Name = "Terms and conditions accepted"
              Description = "Validates that the user accepted the terms and conditions"
              Severity = RuleSeverity.Error
              Condition = fun ctx -> ctx.TermsAccepted
              Message = Some "You must accept the terms and conditions"
              Dependencies = [] }

    [<Fact>]
    let ``RuleEngine should validate required fields`` () =
        // Arrange
        let engine = RuleEngine<UserRegistration>()
        engine.RegisterRule(UserRegistrationRules.usernameRequired)
        
        // Act
        let result1 = engine.EvaluateRule(
            "username_required", 
            { Username = Some "testuser"; Email = None; Password = None; Age = None; TermsAccepted = false })
            
        let result2 = engine.EvaluateRule(
            "username_required", 
            { Username = None; Email = None; Password = None; Age = None; TermsAccepted = false })
        
        // Assert
        result1.IsSuccess |> should be True
        result2.IsSuccess |> should be False
        result2.Message |> Option.get |> should contain "is required"

    [<Fact>]
    let ``RuleEngine should validate string length`` () =
        // Arrange
        let engine = RuleEngine<UserRegistration>()
        engine.RegisterRule(UserRegistrationRules.usernameRequired)
        engine.RegisterRule(UserRegistrationRules.usernameLength)
        
        // Act
        let result1 = engine.EvaluateRule(
            "length_username_3_20", 
            { Username = Some "abc"; Email = None; Password = None; Age = None; TermsAccepted = false })
            
        let result2 = engine.EvaluateRule(
            "length_username_3_20", 
            { Username = Some "ab"; Email = None; Password = None; Age = None; TermsAccepted = false })
        
        // Assert
        result1.IsSuccess |> should be True
        result2.IsSuccess |> should be False
        result2.Message |> Option.get |> should contain "between 3 and 20"

    [<Fact>]
    let ``RuleEngine should validate email format`` () =
        // Arrange
        let engine = RuleEngine<UserRegistration>()
        engine.RegisterRule(UserRegistrationRules.emailRequired)
        engine.RegisterRule(UserRegistrationRules.emailFormat)
        
        // Act
        let result1 = engine.EvaluateRule(
            "email_format", 
            { Username = None; Email = Some "test@example.com"; Password = None; Age = None; TermsAccepted = false })
            
        let result2 = engine.EvaluateRule(
            "email_format", 
            { Username = None; Email = Some "invalid-email"; Password = None; Age = None; TermsAccepted = false })
        
        // Assert
        result1.IsSuccess |> should be True
        result2.IsSuccess |> should be False

    [<Fact>]
    let ``RuleEngine should evaluate all rules`` () =
        // Arrange
        let engine = RuleEngine<UserRegistration>()
        [
            UserRegistrationRules.usernameRequired
            UserRegistrationRules.usernameLength
            UserRegistrationRules.emailRequired
            UserRegistrationRules.emailFormat
            UserRegistrationRules.passwordRequired
            UserRegistrationRules.passwordStrength
            UserRegistrationRules.ageRequirement
            UserRegistrationRules.termsAccepted
        ] |> List.iter engine.RegisterRule
        
        // Act
        let context = {
            Username = Some "testuser"
            Email = Some "test@example.com"
            Password = Some "securepassword123"
            Age = Some 25
            TermsAccepted = true
        }
        
        let results = engine.EvaluateAll(context)
        
        // Assert
        results |> List.forall (fun r -> r.IsSuccess) |> should be True

    [<Fact>]
    let ``RuleEngine should respect dependencies`` () =
        // Arrange
        let engine = RuleEngine<UserRegistration>()
        engine.RegisterRule(UserRegistrationRules.emailRequired)
        engine.RegisterRule(UserRegistrationRules.emailFormat)
        
        // Act & Assert - Should not throw even though email is None
        // because email_format depends on email_required
        (fun () -> 
            engine.EvaluateRule(
                "email_format", 
                { Username = None; Email = None; Password = None; Age = None; TermsAccepted = false })
            |> ignore) |> should not' (throw typeof<Exception>)

    [<Fact>]
    let ``RuleEngine should track evaluation history`` () =
        // Arrange
        let engine = RuleEngine<UserRegistration>()
        engine.RegisterRule(UserRegistrationRules.usernameRequired)
        
        // Act
        engine.EvaluateRule(
            "username_required", 
            { Username = Some "testuser"; Email = None; Password = None; Age = None; TermsAccepted = false })
            
        engine.EvaluateRule(
            "username_required", 
            { Username = None; Email = None; Password = None; Age = None; TermsAccepted = false })
        
        let history = engine.GetRuleHistory("username_required")
        
        // Assert
        history.Length |> should equal 2
        history.[0].IsSuccess |> should be True
        history.[1].IsSuccess |> should be False

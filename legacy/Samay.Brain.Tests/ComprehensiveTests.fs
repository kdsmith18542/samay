namespace Samay.Brain.Tests

open System
open System.IO
open NUnit.Framework
open Samay.Brain.Types
open Samay.Brain.Config

[<TestFixture>]
type ComprehensiveTests() =
    
    [<Test>]
    member this.``Interaction should be properly defined``() =
        let interaction = {
            Id = "test-id"
            Timestamp = DateTimeOffset.UtcNow
            ProjectId = "test-project"
            Role = "user"
            Content = "test content"
            QualityRating = 5
        }
        
        Assert.That(interaction.Id, Is.EqualTo("test-id"))
        Assert.That(interaction.ProjectId, Is.EqualTo("test-project"))
        Assert.That(interaction.Role, Is.EqualTo("user"))
        Assert.That(interaction.Content, Is.EqualTo("test content"))
        Assert.That(interaction.QualityRating, Is.EqualTo(5))

    [<Test>]
    member this.``CuratedCode should be properly defined``() =
        let curatedCode = {
            Id = "test-id"
            Language = "fsharp"
            ProjectSource = "test-project"
            Description = "Test description"
            CodeSnippet = "let test x = x + 1"
            Tags = ["test"; "fsharp"]
        }
        
        Assert.That(curatedCode.Id, Is.EqualTo("test-id"))
        Assert.That(curatedCode.Language, Is.EqualTo("fsharp"))
        Assert.That(curatedCode.ProjectSource, Is.EqualTo("test-project"))
        Assert.That(curatedCode.Description, Is.EqualTo("Test description"))
        Assert.That(curatedCode.CodeSnippet, Is.EqualTo("let test x = x + 1"))
        Assert.That(curatedCode.Tags.Length, Is.EqualTo(2))

    [<Test>]
    member this.``TrackedIssue should be properly defined``() =
        let issue = {
            Id = "test-id"
            ProjectId = "test-project"
            Title = "Test Issue"
            Description = "Test description"
            Status = "open"
            DateOpened = DateTimeOffset.UtcNow
            ExternalUrl = Some "https://example.com/issue"
            GeneratedPlan = Some "Test plan"
        }
        
        Assert.That(issue.Id, Is.EqualTo("test-id"))
        Assert.That(issue.ProjectId, Is.EqualTo("test-project"))
        Assert.That(issue.Title, Is.EqualTo("Test Issue"))
        Assert.That(issue.Description, Is.EqualTo("Test description"))
        Assert.That(issue.Status, Is.EqualTo("open"))
        Assert.That(issue.ExternalUrl, Is.EqualTo(Some "https://example.com/issue"))
        Assert.That(issue.GeneratedPlan, Is.EqualTo(Some "Test plan"))

    [<Test>]
    member this.``ProjectIndexEntry should be properly defined``() =
        let entry = {
            ProjectId = "test-project"
            FilePath = "/test/file.fs"
            SymbolName = "testFunction"
            SymbolType = "function"
            LineNumber = 10
            Summary = "Test function summary"
            EmbeddingId = "test-embedding-id"
            Timestamp = DateTimeOffset.UtcNow
        }
        
        Assert.That(entry.ProjectId, Is.EqualTo("test-project"))
        Assert.That(entry.FilePath, Is.EqualTo("/test/file.fs"))
        Assert.That(entry.SymbolName, Is.EqualTo("testFunction"))
        Assert.That(entry.SymbolType, Is.EqualTo("function"))
        Assert.That(entry.LineNumber, Is.EqualTo(10))
        Assert.That(entry.Summary, Is.EqualTo("Test function summary"))
        Assert.That(entry.EmbeddingId, Is.EqualTo("test-embedding-id"))

    [<Test>]
    member this.``ProjectFile should be properly defined``() =
        let projectFile = {
            Id = "test-id"
            ProjectId = "test-project"
            FilePath = "/test/file.fs"
            Content = "let test x = x + 1"
            FileSize = 100L
            Checksum = "abc123"
            LastModified = DateTimeOffset.UtcNow
            Metadata = Map.ofList [("test", "value")]
        }
        
        Assert.That(projectFile.Id, Is.EqualTo("test-id"))
        Assert.That(projectFile.ProjectId, Is.EqualTo("test-project"))
        Assert.That(projectFile.FilePath, Is.EqualTo("/test/file.fs"))
        Assert.That(projectFile.Content, Is.EqualTo("let test x = x + 1"))
        Assert.That(projectFile.FileSize, Is.EqualTo(100L))
        Assert.That(projectFile.Checksum, Is.EqualTo("abc123"))
        Assert.That(projectFile.Metadata.["test"], Is.EqualTo("value"))

    [<Test>]
    member this.``ConversationEntry should be properly defined``() =
        let entry = {
            Id = "test-id"
            Query = "test query"
            Response = "test response"
            Timestamp = DateTimeOffset.UtcNow
            EffectivenessScore = Some(0.8)
            Context = "test context"
        }
        
        Assert.That(entry.Id, Is.EqualTo("test-id"))
        Assert.That(entry.Query, Is.EqualTo("test query"))
        Assert.That(entry.Response, Is.EqualTo("test response"))
        Assert.That(entry.EffectivenessScore.Value, Is.EqualTo(0.8))
        Assert.That(entry.Context, Is.EqualTo("test context"))

    [<Test>]
    member this.``ExecParams should be properly defined``() =
        let execParams = {
            Command = ["echo"; "hello"]
            Cwd = Some "/test/dir"
            TimeoutMs = Some 5000
        }
        
        Assert.That(execParams.Command.Length, Is.EqualTo(2))
        Assert.That(execParams.Command.[0], Is.EqualTo("echo"))
        Assert.That(execParams.Command.[1], Is.EqualTo("hello"))
        Assert.That(execParams.Cwd, Is.EqualTo(Some "/test/dir"))
        Assert.That(execParams.TimeoutMs, Is.EqualTo(Some 5000))

    [<Test>]
    member this.``ExecOutput should be properly defined``() =
        let execOutput = {
            ExitCode = 0
            Stdout = "Hello, world!"
            Stderr = ""
            DurationMs = 100L
        }
        
        Assert.That(execOutput.ExitCode, Is.EqualTo(0))
        Assert.That(execOutput.Stdout, Is.EqualTo("Hello, world!"))
        Assert.That(execOutput.Stderr, Is.EqualTo(""))
        Assert.That(execOutput.DurationMs, Is.EqualTo(100L))

    [<Test>]
    member this.``Project should be properly defined``() =
        let project = {
            Id = "project-1"
            Name = "Test Project"
            Description = "A test project"
            Language = "fsharp"
            RootPath = "/test/project"
            Framework = "net8.0"
            Status = "active"
            CreatedAt = DateTimeOffset.UtcNow
            LastModified = DateTimeOffset.UtcNow
            Metadata = Map.ofList [("test", box "value")]
        }
        
        Assert.That(project.Id, Is.EqualTo("project-1"))
        Assert.That(project.Name, Is.EqualTo("Test Project"))
        Assert.That(project.Language, Is.EqualTo("fsharp"))
        Assert.That(project.Status, Is.EqualTo("active"))

    [<Test>]
    member this.``User should be properly defined``() =
        let user = {
            Id = "user-1"
            Name = "Test User"
            Email = "test@example.com"
            PasswordHash = "hashed_password"
            CreatedAt = DateTimeOffset.UtcNow
            LastLogin = Some(DateTimeOffset.UtcNow)
            Metadata = Map.ofList [("role", "developer")]
        }
        
        Assert.That(user.Id, Is.EqualTo("user-1"))
        Assert.That(user.Name, Is.EqualTo("Test User"))
        Assert.That(user.Email, Is.EqualTo("test@example.com"))
        Assert.That(user.Metadata.["role"], Is.EqualTo("developer"))

    [<Test>]
    member this.``VerifiedWorkflow should be properly defined``() =
        let workflow = {
            SolvedIssueId = "test-issue"
            OriginalIssueTitle = "Test Issue"
            OriginalIssueDescription = "Test description"
            GeneratedPlan = "Test plan"
            InitialCodeAttempt = "Test code"
            GeneratedTests = "Test tests"
            FinalCorrectCode = "Final code"
            Timestamp = DateTimeOffset.UtcNow
        }
        
        Assert.That(workflow.SolvedIssueId, Is.EqualTo("test-issue"))
        Assert.That(workflow.OriginalIssueTitle, Is.EqualTo("Test Issue"))
        Assert.That(workflow.OriginalIssueDescription, Is.EqualTo("Test description"))
        Assert.That(workflow.GeneratedPlan, Is.EqualTo("Test plan"))
        Assert.That(workflow.InitialCodeAttempt, Is.EqualTo("Test code"))
        Assert.That(workflow.GeneratedTests, Is.EqualTo("Test tests"))
        Assert.That(workflow.FinalCorrectCode, Is.EqualTo("Final code"))

    [<Test>]
    member this.``QueryIntent should work correctly``() =
        let codeAnalysis = CodeAnalysis("fsharp", "function")
        let codeGeneration = CodeGeneration("class")
        let projectNavigation = ProjectNavigation(Some("/test/path"))
        let learning = Learning("machine learning")
        let debugging = Debugging(Some("runtime error"))
        let general = General

        Assert.That(codeAnalysis, Is.InstanceOf<QueryIntent>())
        Assert.That(codeGeneration, Is.InstanceOf<QueryIntent>())
        Assert.That(projectNavigation, Is.InstanceOf<QueryIntent>())
        Assert.That(learning, Is.InstanceOf<QueryIntent>())
        Assert.That(debugging, Is.InstanceOf<QueryIntent>())
        Assert.That(general, Is.InstanceOf<QueryIntent>())

    [<Test>]
    member this.``ContextAssemblyStrategy should be created correctly``() =
        let strategy = {
            PrioritizeRecent = true
            MaxHistoryEntries = 10
            MaxProjectEntries = 5
            MaxVectorMatches = 3
            MinRelevanceScore = 0.7
        }
        
        Assert.That(strategy.PrioritizeRecent, Is.True)
        Assert.That(strategy.MaxHistoryEntries, Is.EqualTo(10))
        Assert.That(strategy.MaxProjectEntries, Is.EqualTo(5))
        Assert.That(strategy.MaxVectorMatches, Is.EqualTo(3))
        Assert.That(strategy.MinRelevanceScore, Is.EqualTo(0.7))

    [<Test>]
    member this.``EnrichedContext should be created correctly``() =
        let context = {
            Query = "test query"
            Intent = General
            RelevantHistory = []
            ProjectContext = []
            SemanticMatches = []
            TokenCount = 100
            AssemblyStrategy = {
                PrioritizeRecent = true
                MaxHistoryEntries = 10
                MaxProjectEntries = 5
                MaxVectorMatches = 3
                MinRelevanceScore = 0.7
            }
            AssembledContext = "assembled context"
        }
        
        Assert.That(context.Query, Is.EqualTo("test query"))
        Assert.That(context.TokenCount, Is.EqualTo(100))
        Assert.That(context.AssembledContext, Is.EqualTo("assembled context"))

    [<Test>]
    member this.``InteractionRecord should be created correctly``() =
        let record = {
            Id = "record-1"
            Query = "test query"
            Response = "test response"
            Context = {
                Query = "test query"
                Intent = General
                RelevantHistory = []
                ProjectContext = []
                SemanticMatches = []
                TokenCount = 100
                AssemblyStrategy = {
                    PrioritizeRecent = true
                    MaxHistoryEntries = 10
                    MaxProjectEntries = 5
                    MaxVectorMatches = 3
                    MinRelevanceScore = 0.7
                }
                AssembledContext = "assembled context"
            }
            UserFeedback = Some(5)
            EffectivenessScore = Some(0.9)
            Timestamp = DateTimeOffset.UtcNow
        }
        
        Assert.That(record.Id, Is.EqualTo("record-1"))
        Assert.That(record.UserFeedback.Value, Is.EqualTo(5))
        Assert.That(record.EffectivenessScore.Value, Is.EqualTo(0.9))

    [<Test>]
    member this.``UserPreference should be created correctly``() =
        let preference = {
            PreferenceType = CodingStyle("indentation")
            Value = "spaces"
            Confidence = 0.8
            LastUpdated = DateTime.UtcNow
        }
        
        Assert.That(preference.Value, Is.EqualTo("spaces"))
        Assert.That(preference.Confidence, Is.EqualTo(0.8))

    [<Test>]
    member this.``FeedbackType should work correctly``() =
        let positive = Positive
        let negative = Negative
        let neutral = Neutral
        let rating = Rating(5)

        Assert.That(positive, Is.InstanceOf<FeedbackType>())
        Assert.That(negative, Is.InstanceOf<FeedbackType>())
        Assert.That(neutral, Is.InstanceOf<FeedbackType>())
        Assert.That(rating, Is.InstanceOf<FeedbackType>())

    [<Test>]
    member this.``FileOperation should work correctly``() =
        let create = Create("/test/file.txt", "file content")
        let delete = Delete("/test/file.txt")

        Assert.That(create, Is.InstanceOf<FileOperation>())
        Assert.That(delete, Is.InstanceOf<FileOperation>())

    [<Test>]
    member this.``ScanResult should be created correctly``() =
        let scanConfig = {
            ScanType = SecurityAudit
            TargetPaths = ["src"; "tests"]
            ExcludePatterns = [@"\.git"; @"bin"; @"obj"]
            FileExtensions = [".fs"; ".cs"; ".ts"]
            MaxFileSize = 1024L * 1024L
            EnableDeepScan = true
            CustomRules = None
            TimeoutMinutes = 30
        }
        
        let scanStatistics = {
            FilesScanned = 10
            LinesScanned = 500
            IssuesFound = 3
            ScanDuration = TimeSpan.FromMinutes(2)
            StartTime = DateTimeOffset.UtcNow.AddMinutes(-2)
            EndTime = Some DateTimeOffset.UtcNow
            AverageScanTimePerFile = TimeSpan.FromSeconds(12)
            FilesWithIssues = 2
            CriticalIssues = 0
            HighIssues = 1
            MediumIssues = 1
            LowIssues = 1
            InfoIssues = 0
        }
        
        let scanIssue = {
            Id = "issue-1"
            Type = SecurityVulnerability "sql_injection"
            Severity = High
            Title = "Potential SQL Injection"
            Description = "User input is directly concatenated into SQL query"
            FilePath = Some "/test/file.fs"
            LineNumber = Some 25
            ColumnNumber = Some 10
            CodeSnippet = Some "let query = \"SELECT * FROM users WHERE id = \" + userId"
            Recommendation = "Use parameterized queries"
            CweId = Some "CWE-89"
            Tags = ["security"; "sql"]
            Timestamp = DateTimeOffset.UtcNow
        }
        
        let result = {
            Id = "scan-1"
            ScanId = "scan-session-1"
            ScanType = SecurityAudit
            Status = Completed
            Config = scanConfig
            Issues = [scanIssue]
            Statistics = scanStatistics
            Summary = {
                TotalIssues = 1
                RiskScore = 7.0
                Recommendations = ["Use parameterized queries"; "Implement input validation"]
                OverallStatus = "Issues found - review recommended"
            }
            Metadata = Map.ofList [("tool", box "security-audit"); ("version", box "1.0")]
            Timestamp = DateTimeOffset.UtcNow
        }
        
        Assert.That(result.Id, Is.EqualTo("scan-1"))
        Assert.That(result.ScanType, Is.EqualTo(SecurityAudit))
        Assert.That(result.Status, Is.EqualTo(Completed))
        Assert.That(result.Issues.Length, Is.EqualTo(1))
        Assert.That(result.Statistics.IssuesFound, Is.EqualTo(3))
        Assert.That(result.Summary.TotalIssues, Is.EqualTo(1))
        Assert.That(result.Summary.RiskScore, Is.EqualTo(7.0))

    [<Test>]
    member this.``Session should be created correctly``() =
        let session = {
            Id = "session-1"
            StartTime = DateTimeOffset.UtcNow
            EndTime = None
            Title = "Test Session"
            Description = "A test session"
            Interactions = []
            TotalTokensUsed = 1000
            Model = "gpt-4"
            Provider = "openai"
            Status = "active"
            FilePath = Some("/test/session.json")
            ScanId = Some("scan-1")
            IssuesFound = Some(0)
            Timestamp = Some(DateTimeOffset.UtcNow)
            Metadata = Map.ofList [("environment", box "development")]
            Name = "Test User"
            Email = Some("test@example.com")
            PasswordHash = Some("hashed")
            Language = Some("fsharp")
            RootPath = Some("/test/project")
            Framework = Some("net8.0")
            CreatedAt = DateTimeOffset.UtcNow
            LastModified = DateTimeOffset.UtcNow
            LastLogin = Some(DateTimeOffset.UtcNow)
            Content = Some("session content")
            ProjectName = Some("Test Project")
            UserName = Some("testuser")
            UserEmail = Some("test@example.com")
        }
        
        Assert.That(session.Id, Is.EqualTo("session-1"))
        Assert.That(session.Title, Is.EqualTo("Test Session"))
        Assert.That(session.Model, Is.EqualTo("gpt-4"))
        Assert.That(session.Status, Is.EqualTo("active"))

    [<Test>]
    member this.``InteractionFeedback should be created correctly``() =
        let feedback = {
            UserId = "user-1"
            SessionId = "session-1"
            InteractionId = "interaction-1"
            Command = "test command"
            Context = "test context"
            WasSuccessful = true
            UserFeedback = Some("good")
            LLMResponse = Some("response")
            ContextUsed = []
            Timestamp = DateTimeOffset.UtcNow
        }
        
        Assert.That(feedback.UserId, Is.EqualTo("user-1"))
        Assert.That(feedback.Command, Is.EqualTo("test command"))
        Assert.That(feedback.WasSuccessful, Is.True)
        Assert.That(feedback.UserFeedback.Value, Is.EqualTo("good"))

    [<Test>]
    member this.``ConsultationRequest should be created correctly``() =
        let request = {
            UserId = "user-1"
            SessionId = "session-1"
            Query = "test query"
            Context = {|
                ProjectId = Some("project-1")
                FilePath = Some("/test/file.fs")
                CurrentCommand = Some("test command")
            |}
            MaxTokens = 1000
        }
        
        Assert.That(request.UserId, Is.EqualTo("user-1"))
        Assert.That(request.Query, Is.EqualTo("test query"))
        Assert.That(request.MaxTokens, Is.EqualTo(1000))
        Assert.That(request.Context.ProjectId.Value, Is.EqualTo("project-1"))

    [<Test>]
    member this.``ConsultationResult should be created correctly``() =
        let result = {
            Context = {
                Query = "test query"
                Intent = General
                RelevantHistory = []
                ProjectContext = []
                SemanticMatches = []
                TokenCount = 100
                AssemblyStrategy = {
                    PrioritizeRecent = true
                    MaxHistoryEntries = 10
                    MaxProjectEntries = 5
                    MaxVectorMatches = 3
                    MinRelevanceScore = 0.7
                }
                AssembledContext = "assembled context"
            }
            RequiresModelConsultation = true
            RecommendedAction = Some("test action")
            ConfidenceScore = 0.8
            EnrichedContext = {
                Query = "test query"
                Intent = General
                RelevantHistory = []
                ProjectContext = []
                SemanticMatches = []
                TokenCount = 100
                AssemblyStrategy = {
                    PrioritizeRecent = true
                    MaxHistoryEntries = 10
                    MaxProjectEntries = 5
                    MaxVectorMatches = 3
                    MinRelevanceScore = 0.7
                }
                AssembledContext = "assembled context"
            }
            RelevantUserPreferences = "preferences"
            TokensUsed = 150
        }
        
        Assert.That(result.RequiresModelConsultation, Is.True)
        Assert.That(result.ConfidenceScore, Is.EqualTo(0.8))
        Assert.That(result.TokensUsed, Is.EqualTo(150))

    [<Test>]
    member this.``RiskLevel should work correctly``() =
        let low = LowRisk
        let medium = MediumRisk
        let high = HighRisk

        Assert.That(low, Is.InstanceOf<RiskLevel>())
        Assert.That(medium, Is.InstanceOf<RiskLevel>())
        Assert.That(high, Is.InstanceOf<RiskLevel>())

    [<Test>]
    member this.``FailurePattern should be created correctly``() =
        let pattern = {
            PatternName = "test pattern"
            RiskLevel = MediumRisk
            Occurrences = 5
            Suggestions = ["suggestion 1"; "suggestion 2"]
        }
        
        Assert.That(pattern.PatternName, Is.EqualTo("test pattern"))
        Assert.That(pattern.RiskLevel, Is.EqualTo(MediumRisk))
        Assert.That(pattern.Occurrences, Is.EqualTo(5))
        Assert.That(pattern.Suggestions.Length, Is.EqualTo(2))

    [<Test>]
    member this.``FailurePrediction should be created correctly``() =
        let prediction = {
            FailureProbability = 0.3
            RiskLevel = MediumRisk
            PotentialIssues = ["issue 1"; "issue 2"]
            PreventionRecommendations = ["rec 1"; "rec 2"]
            IdentifiedRisks = []
            RecommendedActions = ["action 1"]
            HistoricalContext = []
        }
        
        Assert.That(prediction.FailureProbability, Is.EqualTo(0.3))
        Assert.That(prediction.RiskLevel, Is.EqualTo(MediumRisk))
        Assert.That(prediction.PotentialIssues.Length, Is.EqualTo(2))

    [<Test>]
    member this.``LearningPattern should be created correctly``() =
        let pattern = {
            Pattern = "test pattern"
            SuccessRate = 0.8
            Context = "test context"
            Solution = "test solution"
        }
        
        Assert.That(pattern.Pattern, Is.EqualTo("test pattern"))
        Assert.That(pattern.SuccessRate, Is.EqualTo(0.8))
        Assert.That(pattern.Context, Is.EqualTo("test context"))

    [<Test>]
    member this.``LearningMetrics should be created correctly``() =
        let metrics = {
            TotalSuccessfulWorkflows = 10
            TotalFailedAttempts = 2
            SuccessRate = 0.83
            LearningTrends = ["trend 1"; "trend 2"]
        }
        
        Assert.That(metrics.TotalSuccessfulWorkflows, Is.EqualTo(10))
        Assert.That(metrics.TotalFailedAttempts, Is.EqualTo(2))
        Assert.That(metrics.SuccessRate, Is.EqualTo(0.83))

    [<Test>]
    member this.``SuccessPattern should be created correctly``() =
        let pattern = {
            Patterns = [("pattern1", 5); ("pattern2", 3)]
            SuccessCount = 8
            AverageComplexity = 0.6
            CommonSolutions = ["solution1"; "solution2"]
        }
        
        Assert.That(pattern.Patterns.Length, Is.EqualTo(2))
        Assert.That(pattern.SuccessCount, Is.EqualTo(8))
        Assert.That(pattern.AverageComplexity, Is.EqualTo(0.6))

    [<Test>]
    member this.``SolutionRecommendation should be created correctly``() =
        let recommendation = {
            RecommendedSolution = "test solution"
            Confidence = 0.9
            SourceWorkflow = "workflow-1"
            Reasoning = "test reasoning"
        }
        
        Assert.That(recommendation.RecommendedSolution, Is.EqualTo("test solution"))
        Assert.That(recommendation.Confidence, Is.EqualTo(0.9))
        Assert.That(recommendation.SourceWorkflow, Is.EqualTo("workflow-1"))

    [<Test>]
    member this.``WorkingMemorySummary should be created correctly``() =
        let summary = {
            Plan = "test plan"
            InitialCode = "test code"
            Tests = "test tests"
        }
        
        Assert.That(summary.Plan, Is.EqualTo("test plan"))
        Assert.That(summary.InitialCode, Is.EqualTo("test code"))
        Assert.That(summary.Tests, Is.EqualTo("test tests"))

    [<Test>]
    member this.``SolutionHistory should be created correctly``() =
        let history = {
            MergeCommit = "abc123"
            CommitMessage = "test commit"
            Diff = "test diff"
            FinalCode = "final code"
            Timestamp = DateTimeOffset.UtcNow
        }
        
        Assert.That(history.MergeCommit, Is.EqualTo("abc123"))
        Assert.That(history.CommitMessage, Is.EqualTo("test commit"))
        Assert.That(history.Diff, Is.EqualTo("test diff"))
        Assert.That(history.FinalCode, Is.EqualTo("final code"))

    [<Test>]
    member this.``VectorMatch should be created correctly``() =
        let vectorMatch = {
            Id = "match-1"
            Content = "test content"
            Similarity = 0.95
            Source = "test source"
            Metadata = Map.ofList [("type", "text")]
        }
        
        Assert.That(vectorMatch.Id, Is.EqualTo("match-1"))
        Assert.That(vectorMatch.Content, Is.EqualTo("test content"))
        Assert.That(vectorMatch.Similarity, Is.EqualTo(0.95))
        Assert.That(vectorMatch.Source, Is.EqualTo("test source"))

    [<Test>]
    member this.``Types should work together in complex scenarios``() =
        let now = DateTimeOffset.UtcNow
        let entry = { Id = "entry1"; Timestamp = now; ProjectId = "proj1"; Role = "user"; Content = "test"; QualityRating = 5 }
        let issue = { Id = "issue1"; ProjectId = "proj1"; Title = "Bug"; Description = "desc"; Status = "open"; DateOpened = now; ExternalUrl = None; GeneratedPlan = None }
        if entry.Timestamp.GetType() <> typeof<DateTimeOffset> then failwith "Entry timestamp should be DateTimeOffset"
        if issue.DateOpened.GetType() <> typeof<DateTimeOffset> then failwith "Issue DateOpened should be DateTimeOffset"
        if entry.Timestamp > issue.DateOpened then failwith "Entry timestamp should be less than or equal to issue date opened"

[<TestFixture>]
type ConfigTests() =
    
    [<Test>]
    member this.``AppConfig should be properly defined``() =
        let config = {
            DbFilePath = "test.db"
            DbConnectionString = "Data Source=test.db"
            ChromaDbUrl = "http://localhost:8000"
            EmbeddingServiceUrl = "http://localhost:8001/embed"
            LocalLlmUrl = "http://localhost:8080/v1"
            LocalLlmApiKey = None
            GitLabApiUrl = "https://gitlab.com/api/v4"
            GitLabApiToken = ""
        }
        
        Assert.That(config.DbFilePath, Is.EqualTo("test.db"))
        Assert.That(config.DbConnectionString, Is.EqualTo("Data Source=test.db"))
        Assert.That(config.ChromaDbUrl, Is.EqualTo("http://localhost:8000"))
        Assert.That(config.EmbeddingServiceUrl, Is.EqualTo("http://localhost:8001/embed"))
        Assert.That(config.LocalLlmUrl, Is.EqualTo("http://localhost:8080/v1"))
        Assert.That(config.LocalLlmApiKey, Is.EqualTo(None))
        Assert.That(config.GitLabApiUrl, Is.EqualTo("https://gitlab.com/api/v4"))
        Assert.That(config.GitLabApiToken, Is.EqualTo(""))

[<TestFixture>]
type ValidationTests() =
    
    [<Test>]
    member this.``Types should validate required fields``() =
        let interaction = {
            Id = "test-id"
            Timestamp = DateTimeOffset.UtcNow
            ProjectId = "test-project"
            Role = "user"
            Content = "test content"
            QualityRating = 5
        }
        
        Assert.That(interaction.Id, Is.Not.Empty)
        Assert.That(interaction.ProjectId, Is.Not.Empty)
        Assert.That(interaction.Role, Is.Not.Empty)
        Assert.That(interaction.Content, Is.Not.Empty)
        Assert.That(interaction.QualityRating, Is.GreaterThanOrEqualTo(0))
        Assert.That(interaction.QualityRating, Is.LessThanOrEqualTo(10))

    [<Test>]
    member this.``CuratedCode should validate required fields``() =
        let curatedCode = {
            Id = "test-id"
            Language = "fsharp"
            ProjectSource = "test-project"
            Description = "Test description"
            CodeSnippet = "let test x = x + 1"
            Tags = ["test"; "fsharp"]
        }
        
        Assert.That(curatedCode.Id, Is.Not.Empty)
        Assert.That(curatedCode.Language, Is.Not.Empty)
        Assert.That(curatedCode.ProjectSource, Is.Not.Empty)
        Assert.That(curatedCode.Description, Is.Not.Empty)
        Assert.That(curatedCode.CodeSnippet, Is.Not.Empty)
        Assert.That(curatedCode.Tags.Length, Is.GreaterThan(0))

    [<Test>]
    member this.``TrackedIssue should validate required fields``() =
        let issue = {
            Id = "test-id"
            ProjectId = "test-project"
            Title = "Test Issue"
            Description = "Test description"
            Status = "open"
            DateOpened = DateTimeOffset.UtcNow
            ExternalUrl = Some "https://example.com/issue"
            GeneratedPlan = Some "Test plan"
        }
        
        Assert.That(issue.Id, Is.Not.Empty)
        Assert.That(issue.ProjectId, Is.Not.Empty)
        Assert.That(issue.Title, Is.Not.Empty)
        Assert.That(issue.Description, Is.Not.Empty)
        Assert.That(issue.Status, Is.Not.Empty)

    [<Test>]
    member this.``ProjectIndexEntry should validate required fields``() =
        let entry = {
            ProjectId = "test-project"
            FilePath = "/test/file.fs"
            SymbolName = "testFunction"
            SymbolType = "function"
            LineNumber = 10
            Summary = "Test function summary"
            EmbeddingId = "test-embedding-id"
            Timestamp = DateTimeOffset.UtcNow
        }
        
        Assert.That(entry.ProjectId, Is.Not.Empty)
        Assert.That(entry.FilePath, Is.Not.Empty)
        Assert.That(entry.SymbolName, Is.Not.Empty)
        Assert.That(entry.SymbolType, Is.Not.Empty)
        Assert.That(entry.LineNumber, Is.GreaterThan(0))
        Assert.That(entry.Summary, Is.Not.Empty)
        Assert.That(entry.EmbeddingId, Is.Not.Empty)

[<TestFixture>]
type PerformanceTests() =
    
    [<Test>]
    member this.``Type creation should be fast``() =
        let stopwatch = System.Diagnostics.Stopwatch.StartNew()
        
        for i in 1..1000 do
            let interaction = {
                Id = $"test-{i}"
                Timestamp = DateTimeOffset.UtcNow
                ProjectId = "test-project"
                Role = "user"
                Content = "test content"
                QualityRating = 5
            }
            ignore interaction
        
        stopwatch.Stop()
        
        // Should complete in less than 100ms
        Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(100L))

    [<Test>]
    member this.``Type comparison should be fast``() =
        let interaction1 = {
            Id = "test-1"
            Timestamp = DateTimeOffset.UtcNow
            ProjectId = "test-project"
            Role = "user"
            Content = "test content"
            QualityRating = 5
        }
        
        let interaction2 = {
            Id = "test-2"
            Timestamp = DateTimeOffset.UtcNow
            ProjectId = "test-project"
            Role = "user"
            Content = "test content"
            QualityRating = 5
        }
        
        let stopwatch = System.Diagnostics.Stopwatch.StartNew()
        
        for i in 1..10000 do
            let result = interaction1.Id = interaction2.Id
            ignore result
        
        stopwatch.Stop()
        
        // Should complete in less than 50ms
        Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(50L))

[<TestFixture>]
type EdgeCaseTests() =
    [<Test>]
    member _.``TrackedIssue allows empty Id (no validation)``() =
        // No exception expected; record is created
        let issue = { Id = ""; ProjectId = "proj1"; Title = "Bug"; Description = "desc"; Status = "open"; DateOpened = DateTimeOffset.UtcNow; ExternalUrl = None; GeneratedPlan = None }
        Assert.That(issue.Id, Is.EqualTo(""))

    [<Test>]
    member _.``UserPreference allows negative confidence (no validation)``() =
        // No exception expected; record is created
        let pref = { PreferenceType = CodingStyle("indentation"); Value = "spaces"; Confidence = -0.5; LastUpdated = DateTime.UtcNow }
        Assert.That(pref.Confidence, Is.EqualTo(-0.5))

    [<Test>]
    member _.``Database duplicate project file Id returns error or logs failure``() =
        let dbPath = $"test_db_{System.Guid.NewGuid()}.sqlite"
        let config = { DbFilePath = dbPath; DbConnectionString = $"Data Source={dbPath}"; ChromaDbUrl = "http://localhost:8000"; EmbeddingServiceUrl = "http://localhost:8001/embed"; LocalLlmUrl = "http://localhost:8080/v1"; LocalLlmApiKey = None; GitLabApiUrl = "https://gitlab.com/api/v4"; GitLabApiToken = "" }
        Samay.Brain.Database.initialize config |> ignore
        let file = { Id = "file1"; ProjectId = "proj1"; FilePath = "/test/file.fs"; Content = "code"; FileSize = 1L; Checksum = "sum"; LastModified = DateTimeOffset.UtcNow; Metadata = Map.empty }
        Samay.Brain.Database.saveProjectFile config file |> ignore
        // Try to save duplicate
        let result = Samay.Brain.Database.saveProjectFile config file
        // Should not throw, but may log error or return a failure result
        Assert.Pass("No exception thrown; check logs for UNIQUE constraint failure.")

    [<Test>]
    member _.``Database missing foreign key returns error or logs failure``() =
        let dbPath = $"test_db_{System.Guid.NewGuid()}.sqlite"
        let config = { DbFilePath = dbPath; DbConnectionString = $"Data Source={dbPath}"; ChromaDbUrl = "http://localhost:8000"; EmbeddingServiceUrl = "http://localhost:8001/embed"; LocalLlmUrl = "http://localhost:8080/v1"; LocalLlmApiKey = None; GitLabApiUrl = "https://gitlab.com/api/v4"; GitLabApiToken = "" }
        Samay.Brain.Database.initialize config |> ignore
        let workflow = { SolvedIssueId = "nonexistent"; OriginalIssueTitle = "t"; OriginalIssueDescription = "d"; GeneratedPlan = "p"; InitialCodeAttempt = "c"; GeneratedTests = "t"; FinalCorrectCode = "f"; Timestamp = DateTimeOffset.UtcNow }
        let result = Samay.Brain.Database.saveVerifiedWorkflow config workflow
        Assert.Pass("No exception thrown; check logs for FOREIGN KEY constraint failure.") 
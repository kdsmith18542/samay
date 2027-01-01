module Samay.Core.Tests.RedactionTests

open Xunit
open Samay.Core

[<Fact>]
let ``redacts common API keys, tokens and private keys`` () =
    let text =
        "OPENAI_API_KEY=sk-proj-1234567890abcdefXYZ\n" +
        "github token ghp_1234567890abcdefghij1234567890\n" +
        "aws AKIAIOSFODNN7EXAMPLE\n" +
        "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBg\n-----END PRIVATE KEY-----"
    let redacted = SecretRedaction.redact text
    Assert.DoesNotContain("1234567890abcdefXYZ", redacted)
    Assert.DoesNotContain("ghp_", redacted)
    Assert.DoesNotContain("AKIAIOSFODNN7EXAMPLE", redacted)
    Assert.DoesNotContain("MIIEvQIBADANBg", redacted)
    Assert.Contains("OPENAI_API_KEY=[REDACTED]", redacted)
    Assert.Contains("[REDACTED PRIVATE KEY]", redacted)

[<Fact>]
let ``redacts credential assignments, headers and URL passwords`` () =
    let json = """{"api_key": "my-secret-value", "user": "alice"}"""
    let redactedJson = SecretRedaction.redact json
    Assert.DoesNotContain("my-secret-value", redactedJson)
    Assert.Contains("""api_key": "[REDACTED]""", redactedJson)
    Assert.Contains("alice", redactedJson)

    let header = "Authorization: Bearer abcdef1234567890\nproxy: http://user:hunter2@example.test/path"
    let redactedHeader = SecretRedaction.redact header
    Assert.DoesNotContain("abcdef1234567890", redactedHeader)
    Assert.DoesNotContain("hunter2", redactedHeader)
    Assert.Contains("http://user:[REDACTED]@example.test/path", redactedHeader)

    let db = "postgres://app:s3cr3t@db.internal:5432/samay"
    Assert.Equal("postgres://app:[REDACTED]@db.internal:5432/samay", SecretRedaction.redact db)

[<Fact>]
let ``leaves ordinary text and non-secret settings unchanged`` () =
    let text = "The token limit is 100 and refresh tokens work. max_tokens: 100"
    Assert.Equal(text, SecretRedaction.redact text)
    let once = SecretRedaction.redact "password='hello' token: abc"
    Assert.Equal(once, SecretRedaction.redact once)
    Assert.DoesNotContain("hello", once)
    Assert.DoesNotContain("abc", once)

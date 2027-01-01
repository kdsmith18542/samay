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

[<Theory>]
[<InlineData("PGPASSWORD=hunter2x psql -h db", "PGPASSWORD=[REDACTED] psql -h db")>]
[<InlineData("DB_PASS=hunter2x make", "DB_PASS=[REDACTED] make")>]
[<InlineData("REDIS_AUTH='hunter2x y' make", "REDIS_AUTH=[REDACTED] make")>]
[<InlineData("dbPassword=hunter2x", "dbPassword=[REDACTED]")>]
[<InlineData("accessToken: 'abcdefgh12345678'", "accessToken: '[REDACTED]'")>]
[<InlineData("passphrase=hunter2x", "passphrase=[REDACTED]")>]
[<InlineData("API_KEY=\"hun'ter2x\" make", "API_KEY=\"[REDACTED]\" make")>]
[<InlineData("API_KEY=\"hunter2x and cut", "API_KEY=\"[REDACTED]")>]
[<InlineData("{\\\"password\\\":\\\"hunter2x\\\",\\\"user\\\":\\\"al\\\"}", "{\\\"password\\\":\\\"[REDACTED]\\\",\\\"user\\\":\\\"al\\\"}")>]
[<InlineData("mysql -u root -phunter2x app", "mysql -u root -p[REDACTED] app")>]
[<InlineData("mysqldump -P 3306 -p'hunter 2x' app", "mysqldump -P 3306 -p[REDACTED] app")>]
[<InlineData("mysql --password hunter2x app", "mysql --password [REDACTED] app")>]
[<InlineData("gcloud --access-token hunter2x ls", "gcloud --access-token [REDACTED] ls")>]
[<InlineData("sshpass -p hunter2x ssh host", "sshpass -p [REDACTED] ssh host")>]
[<InlineData("docker login -u me -p hunter2x registry", "docker login -u me -p [REDACTED] registry")>]
[<InlineData("redis-cli -h db -a hunter2x ping", "redis-cli -h db -a [REDACTED] ping")>]
[<InlineData("curl -u admin:hunter2x https://example.test", "curl -u admin:[REDACTED] https://example.test")>]
[<InlineData("curl -s --user \"admin:hunter 2x\" https://example.test", "curl -s --user \"admin:[REDACTED]\" https://example.test")>]
[<InlineData("curl -H \"Accept: x\" -u admin:hunter2x https://example.test", "curl -H \"Accept: x\" -u admin:[REDACTED] https://example.test")>]
[<InlineData("redis://:hunter2x@db:6379", "redis://:[REDACTED]@db:6379")>]
[<InlineData("postgres://app:hun@ter2x@db/samay", "postgres://app:[REDACTED]@db/samay")>]
[<InlineData("curl -H 'Cookie: session=hunter2x; theme=dark' https://example.test", "curl -H 'Cookie: [REDACTED]' https://example.test")>]
let ``redacts passwords in commands, variables and settings`` (text: string) (expected: string) =
    let redacted = SecretRedaction.redact text
    Assert.Equal(expected, redacted)
    Assert.Equal(expected, SecretRedaction.redact redacted)

[<Fact>]
let ``redacts service tokens and webhook addresses`` () =
    let body = String.replicate 9 "aB3d"
    for text in
        [ "hf_" + body
          "pypi-" + body
          "https://" + body + "@github.com/o/r"
          "https://hooks.slack.com/services/T0/B0/" + body
          "https://discord.com/api/webhooks/1/" + body ] do
        Assert.DoesNotContain(body, SecretRedaction.redact text)

[<Theory>]
[<InlineData("let run (cancellationToken: CancellationToken) = task")>]
[<InlineData("NO_AUTH=true first_pass=1 TWO_PASS=0")>]
[<InlineData("docker run -p 8080:80 nginx")>]
[<InlineData("mkdir -p src/app && mysql -p < dump.sql")>]
[<InlineData("echo hunter2x | docker login --password-stdin")>]
[<InlineData("curl -u admin https://example.test/a:b")>]
[<InlineData("git clone https://github.com/o/r && OLDPWD=/home/me ls")>]
[<InlineData("The password: see the vault")>]
let ``leaves commands and code without secrets readable`` (text: string) =
    let expected = text.Replace("password: see", "password: [REDACTED]")
    Assert.Equal(expected, SecretRedaction.redact text)

[<Fact>]
let ``redaction stays fast on long single-line text`` () =
    let text = String.replicate 4000 "mysql curl docker token_ab -p" + String.replicate 50000 "a" + String.replicate 20000 "\\\""
    let watch = System.Diagnostics.Stopwatch.StartNew()
    SecretRedaction.redact text |> ignore
    Assert.InRange(watch.Elapsed.TotalSeconds, 0.0, 10.0)

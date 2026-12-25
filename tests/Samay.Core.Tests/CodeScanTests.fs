module Samay.Core.Tests.CodeScanTests

open System
open System.IO
open Xunit
open Samay.Tools

let private mkTempDir () =
    let dir = Path.Combine(Path.GetTempPath(), "samay-scan-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    dir

[<Fact>]
let ``scan detects todo, eval and debug logging with locations`` () =
    let dir = mkTempDir ()
    File.WriteAllText(Path.Combine(dir, "app.ts"), "// TODO: handle errors\nconst x = eval(input);\nconsole.log('debug');\nconst ok = 1;\n")
    match CodeScan.scanFile dir "app.ts" with
    | Error e -> Assert.Fail e
    | Ok findings ->
        Assert.True(findings.Length >= 3)
        Assert.Contains(findings, fun f -> f.Message.Contains("TODO") && f.Line = 1)
        Assert.Contains(findings, fun f -> f.Message.Contains("eval") && f.Line = 2 && f.Type = "error" && f.Severity = "high")
        Assert.Contains(findings, fun f -> f.Message.Contains("console.log") && f.Line = 3)

[<Fact>]
let ``scan returns no findings for clean files`` () =
    let dir = mkTempDir ()
    File.WriteAllText(Path.Combine(dir, "clean.fs"), "module Clean\n\nlet add a b = a + b\n")
    match CodeScan.scanFile dir "clean.fs" with
    | Error e -> Assert.Fail e
    | Ok findings -> Assert.Empty findings

[<Fact>]
let ``scan rejects paths outside the workspace and missing files`` () =
    let dir = mkTempDir ()
    match CodeScan.scanFile dir "../outside.txt" with
    | Error msg -> Assert.Contains("outside the project workspace", msg)
    | Ok _ -> Assert.Fail("expected an error for path traversal")
    match CodeScan.scanFile dir "missing.fs" with
    | Error msg -> Assert.Contains("File not found", msg)
    | Ok _ -> Assert.Fail("expected an error for a missing file")

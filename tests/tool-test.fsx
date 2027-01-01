// Tests an installed samay command: CLI smoke checks and MCP over stdio.
// Requires no network, model server or external service.
// Usage: dotnet fsi tests/tool-test.fsx <path-to-samay>
open System
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Xml.Linq

exception ConformanceFailure of string

let fail (message: string) = raise (ConformanceFailure message)
let ok (message: string) = printfn "ok  %s" message

let rec findRoot (dir: string) =
    if File.Exists(Path.Combine(dir, "Directory.Build.props")) then dir
    else
        let parent = Directory.GetParent dir
        if isNull parent then fail "Directory.Build.props not found above the current directory"
        else findRoot parent.FullName

let args = fsi.CommandLineArgs |> Array.skip 1
if args.Length <> 1 then
    eprintfn "usage: dotnet fsi tests/tool-test.fsx <path-to-samay>"
    exit 2

let toolPath = Path.GetFullPath args.[0]
let root = findRoot (Directory.GetCurrentDirectory())
let props = XDocument.Load(Path.Combine(root, "Directory.Build.props"))
let version =
    props.Descendants()
    |> Seq.tryFind (fun e -> e.Name.LocalName = "Version")
    |> Option.map (fun e -> e.Value.Trim())
    |> Option.defaultValue ""

let runWith (environment: (string * string) list) (workingDir: string) (exe: string) (arguments: string list) (stdinText: string option) (timeoutMs: int) =
    let psi = ProcessStartInfo(exe)
    psi.UseShellExecute <- false
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.RedirectStandardInput <- stdinText.IsSome
    psi.WorkingDirectory <- workingDir
    let utf8 = Text.UTF8Encoding false
    psi.StandardOutputEncoding <- utf8
    psi.StandardErrorEncoding <- utf8
    if stdinText.IsSome then psi.StandardInputEncoding <- utf8
    for arg in arguments do
        psi.ArgumentList.Add arg
    // Ignore any SAMAY_* variables from the calling environment so the checks are reproducible.
    for key in psi.Environment.Keys |> Seq.filter (fun k -> k.StartsWith("SAMAY_", StringComparison.OrdinalIgnoreCase)) |> Seq.toList do
        psi.Environment.Remove key |> ignore
    psi.Environment.Remove "CLAUDE_PROJECT_DIR" |> ignore
    for name, value in environment do psi.Environment.[name] <- value
    use proc = new Process()
    proc.StartInfo <- psi
    if not (proc.Start()) then fail (sprintf "could not start %s" exe)
    match stdinText with
    | Some text ->
        proc.StandardInput.Write text
        proc.StandardInput.Close()
    | None -> ()
    let outTask = proc.StandardOutput.ReadToEndAsync()
    let errTask = proc.StandardError.ReadToEndAsync()
    if not (proc.WaitForExit timeoutMs) then
        try proc.Kill(true) with _ -> ()
        fail (sprintf "%s %s timed out after %d ms" exe (String.concat " " arguments) timeoutMs)
    let stdout = outTask.GetAwaiter().GetResult()
    let stderr = errTask.GetAwaiter().GetResult()
    proc.ExitCode, stdout, stderr

let run = runWith []

let checkExit (what: string) (code: int) (stdout: string) (stderr: string) =
    if code <> 0 then
        fail (sprintf "%s exited with code %d\n--- stdout ---\n%s\n--- stderr ---\n%s" what code stdout stderr)

let checkContains (what: string) (needle: string) (text: string) =
    if not (text.Contains(needle, StringComparison.Ordinal)) then
        fail (sprintf "%s: expected output to contain %A\n--- output ---\n%s" what needle text)

let tryProp (element: JsonElement) (name: string) =
    let mutable value = Unchecked.defaultof<JsonElement>
    if element.ValueKind = JsonValueKind.Object && element.TryGetProperty(name, &value) then Some value
    else None

let requireProp (what: string) (element: JsonElement) (name: string) =
    match tryProp element name with
    | Some value -> value
    | None -> fail (sprintf "%s: JSON object is missing property %A: %s" what name (element.GetRawText()))

let propString (element: JsonElement) (name: string) =
    match tryProp element name with
    | Some value when value.ValueKind = JsonValueKind.String -> value.GetString()
    | _ -> ""

let propInt (element: JsonElement) (name: string) =
    match tryProp element name with
    | Some value when value.ValueKind = JsonValueKind.Number ->
        let mutable number = 0
        if value.TryGetInt32(&number) then Some number else None
    | _ -> None

let checkRpc (what: string) (id: int) (response: JsonElement) =
    if propString response "jsonrpc" <> "2.0" then
        fail (sprintf "%s: response id %d is not JSON-RPC 2.0: %s" what id (response.GetRawText()))
    if propInt response "id" <> Some id then
        fail (sprintf "%s: expected response id %d, got %s" what id (response.GetRawText()))

let tempRoot = Path.Combine(Path.GetTempPath(), "samay-conformance-" + Guid.NewGuid().ToString("N"))

let cleanup () =
    try
        if Directory.Exists tempRoot then Directory.Delete(tempRoot, true)
    with _ -> ()

let checks () =
    if version = "" then fail "Directory.Build.props has no <Version>"
    if not (File.Exists toolPath) then fail (sprintf "tool not found: %s" toolPath)
    Directory.CreateDirectory tempRoot |> ignore
    let configPath = Path.Combine(tempRoot, "config.json")

    // 1. Version and help.
    let code, out, err = run tempRoot toolPath [ "--version" ] None 30000
    checkExit "samay --version" code out err
    let actualVersion = out.Trim()
    if actualVersion <> sprintf "samay %s" version then
        fail (sprintf "samay --version printed %A, expected \"samay %s\"" actualVersion version)
    ok (sprintf "samay --version prints %s" actualVersion)

    let code, out, err = run tempRoot toolPath [ "--help" ] None 30000
    checkExit "samay --help" code out err
    for command in [ "mcp"; "ask"; "memory"; "workflows"; "failures"; "stats"; "backup"; "index"; "recall"; "hook"; "doctor"; "init" ] do
        checkContains "samay --help" command out
    ok "samay --help lists the documented commands"

    // 2. Config init and offline doctor.
    let code, out, err = run tempRoot toolPath [ "init"; "--config"; configPath ] None 30000
    checkExit "samay init" code out err
    if not (File.Exists configPath) then fail "samay init did not write the config file"
    let configText = File.ReadAllText configPath
    if not (configText.Contains("\"provider\"", StringComparison.Ordinal)) then
        fail "samay init wrote a config file without a provider section"
    ok "samay init writes a config file"

    let ownConfig = Path.Combine(tempRoot, "own-config.json")
    let ownText = """{"provider":{"apiKey":"keep-me"}}"""
    File.WriteAllText(ownConfig, ownText)
    let code, out, err = run tempRoot toolPath [ "init"; "--config"; ownConfig ] None 30000
    checkExit "samay init with an existing file" code out err
    checkContains "samay init with an existing file" "left unchanged" out
    if File.ReadAllText ownConfig <> ownText then fail "samay init changed an existing config file"
    ok "samay init keeps an existing config file"

    let dataDir = Path.Combine(tempRoot, "data")
    let code, out, err =
        run tempRoot toolPath [ "doctor"; "--config"; configPath; "--data-dir"; dataDir; "--mock" ] None 60000
    checkExit "samay doctor" code out err
    checkContains "samay doctor" "Samay doctor" out
    checkContains "samay doctor" "ok, reachable" out
    checkContains "samay doctor" "provider   : mock" out
    checkContains "samay doctor" "built-in local neural embedder" out
    checkContains "samay doctor" "claude hook:" out
    checkContains "samay doctor" "failures   : 0" out
    let code, out, err =
        run tempRoot toolPath
            [ "doctor"; "--config"; configPath; "--data-dir"; dataDir; "--mock"
              "--settings"; Path.Combine(tempRoot, "no-claude-settings.json"); "--json" ]
            None 60000
    checkExit "samay doctor --json" code out err
    checkContains "samay doctor --json" "\"hookInstalled\": false" out
    checkContains "samay doctor --json" "\"stats\":" out
    let doctorDb = Path.Combine(dataDir, "samay.db")
    if not (File.Exists doctorDb) then fail (sprintf "samay doctor did not create %s" doctorDb)
    ok "samay doctor creates and reaches the SQLite database offline"

    // 3. CLI memory round-trip.
    let cliDb = Path.Combine(tempRoot, "cli.db")
    let code, out, err =
        run tempRoot toolPath
            [ "memory"; "add"; "Conformance smoke"; "Stored by the tool test."
              "--config"; configPath; "--db"; cliDb; "--project-id"; "conformance"; "--json" ]
            None 60000
    checkExit "samay memory add" code out err
    checkContains "samay memory add" "Conformance smoke" out

    let code, out, err =
        run tempRoot toolPath
            [ "memory"; "search"; "Conformance smoke"
              "--config"; configPath; "--db"; cliDb; "--project-id"; "conformance"; "--json" ]
            None 60000
    checkExit "samay memory search" code out err
    checkContains "samay memory search" "Conformance smoke" out
    ok "samay memory add/search round-trips through SQLite"

    // Capture hook, secret redaction and failure -> workflow links.
    let hookDb = Path.Combine(tempRoot, "hook.db")
    let hookedCwd = Path.Combine(tempRoot, "hooked-project")
    Directory.CreateDirectory hookedCwd |> ignore
    let hookPayload =
        sprintf """{"session_id":"s1","cwd":%s,"hook_event_name":"PostToolUseFailure","tool_name":"Bash","tool_input":{"command":"npm run build --token=supersecret123"},"error":"Exit code 1\nOPENAI_API_KEY=sk-proj-1234567890abcdefXYZ"}"""
            (JsonSerializer.Serialize hookedCwd)
    let code, out, err =
        run tempRoot toolPath [ "hook"; "claude"; "--config"; configPath; "--db"; hookDb ] (Some hookPayload) 60000
    checkExit "samay hook claude" code out err
    let code, out, err =
        run tempRoot toolPath
            [ "failures"; "list"; "--config"; configPath; "--db"; hookDb; "--project-id"; "hooked-project"; "--json" ]
            None 60000
    checkExit "samay failures list after hook" code out err
    checkContains "captured failure" "npm run build" out
    checkContains "captured failure" "hooked-project" out
    for secret in [ "supersecret123"; "sk-proj-1234567890abcdefXYZ" ] do
        if out.Contains(secret, StringComparison.Ordinal) then
            fail (sprintf "samay hook claude stored a secret: %s" secret)
    ok "samay hook claude captures failed commands and redacts secrets"

    // Automatic recall, as the Claude Code hook and the OpenCode plugin call it.
    let promptEvent (prompt: string) =
        sprintf """{"session_id":"s1","cwd":%s,"hook_event_name":"UserPromptSubmit","prompt":%s}"""
            (JsonSerializer.Serialize hookedCwd) (JsonSerializer.Serialize prompt)
    let hookPrompt prompt extra =
        let code, out, err =
            run tempRoot toolPath ([ "hook"; "claude"; "--config"; configPath; "--db"; hookDb ] @ extra) (Some (promptEvent prompt)) 60000
        checkExit "samay hook claude with a prompt" code out err
        out.Trim()
    // A busy machine can take longer than the hook's time limit, which then adds nothing.
    let recalled =
        Seq.init 5 (fun _ -> hookPrompt "npm run build fails with exit code 1, can you fix it" [])
        |> Seq.tryFind (fun out -> out <> "")
        |> Option.defaultValue "{}"
    use recalledDoc = JsonDocument.Parse recalled
    let hookOutput = requireProp "recall hook" recalledDoc.RootElement "hookSpecificOutput"
    if propString hookOutput "hookEventName" <> "UserPromptSubmit" then fail (sprintf "recall hook output: %s" recalled)
    checkContains "recall hook" "npm run build" (propString hookOutput "additionalContext")
    for prompt, extra in [ "add a dark mode toggle", []; "npm run build fails", [ "--project-id"; "another-project" ] ] do
        let out = hookPrompt prompt extra
        if out <> "" then fail (sprintf "recall hook added text to %A: %s" prompt out)
    let code, out, err =
        run tempRoot toolPath
            [ "recall"; "--project"; hookedCwd; "--config"; configPath; "--db"; hookDb ] (Some "npm run build fails with exit code 1") 60000
    checkExit "samay recall" code out err
    checkContains "samay recall" "npm run build" out
    // A command that fails in a subfolder belongs to the folder the session started in.
    let subfolder = Path.Combine(hookedCwd, "api")
    Directory.CreateDirectory subfolder |> ignore
    let subfolderFailure =
        sprintf """{"cwd":%s,"hook_event_name":"PostToolUseFailure","tool_name":"Bash","tool_input":{"command":"docker build -t api ."},"error":"No matching distribution found for torch"}"""
            (JsonSerializer.Serialize subfolder)
    let code, out, err =
        runWith [ "CLAUDE_PROJECT_DIR", hookedCwd ] tempRoot toolPath
            [ "hook"; "claude"; "--config"; configPath; "--db"; hookDb ] (Some subfolderFailure) 60000
    checkExit "samay hook claude in a subfolder" code out err
    let code, out, err =
        run tempRoot toolPath
            [ "recall"; "the docker build can't find torch"; "--project"; hookedCwd; "--config"; configPath; "--db"; hookDb ] None 60000
    checkExit "samay recall of a subfolder's failure" code out err
    checkContains "samay recall of a subfolder's failure" "docker build -t api ." out
    let broken = Path.Combine(tempRoot, "broken.db")
    File.WriteAllText(broken, String.replicate 200 "not a database ")
    let code, out, err =
        run tempRoot toolPath [ "hook"; "claude"; "--config"; configPath; "--db"; broken ] (Some (promptEvent "npm run build fails")) 60000
    checkExit "recall hook with a broken database" code out err
    if out <> "" then fail (sprintf "recall hook printed %A for a broken database" out)
    let plugins = Path.Combine(tempRoot, "opencode", "plugins")
    for command, expected in [ "install", "Installed"; "status", "is installed"; "uninstall", "Removed" ] do
        let code, out, err = run tempRoot toolPath [ "hook"; command; "opencode"; "--plugins-dir"; plugins ] None 30000
        checkExit (sprintf "samay hook %s opencode" command) code out err
        checkContains (sprintf "samay hook %s opencode" command) expected out
    ok "automatic recall adds what fits a prompt, and nothing otherwise"

    let linkDb = Path.Combine(tempRoot, "link.db")
    let linkCommon = [ "--config"; configPath; "--db"; linkDb; "--project-id"; "linkp" ]
    let code, out, err =
        run tempRoot toolPath
            (["failures"; "record"; "--title"; "Database locked"; "--description"; "Run migration"
              "--error"; "SQLITE_BUSY"; "--attempt"; "sqlite3 migrate"] @ linkCommon) None 60000
    checkExit "samay failures record" code out err
    let code, out, err =
        run tempRoot toolPath
            (["workflows"; "record"; "--title"; "Enable busy timeout"; "--description"; "Fix lock"
              "--plan"; "Set busytimeout"; "--result"; "PRAGMA busy_timeout=5000"; "--evidence"; "tests pass"] @ linkCommon) None 60000
    checkExit "samay workflows record" code out err
    let code, out, err =
        run tempRoot toolPath (["failures"; "link"; "1"; "--workflow"; "1"] @ linkCommon) None 60000
    checkExit "samay failures link" code out err
    checkContains "samay failures link" "Linked failure #1 to workflow #1" out
    let code, out, err =
        run tempRoot toolPath (["failures"; "search"; "locked"] @ linkCommon) None 60000
    checkExit "samay failures search after link" code out err
    checkContains "linked failure search" "Solved by workflow #1" out
    checkContains "linked failure search" "busy_timeout=5000" out
    let code, out, err =
        run tempRoot toolPath (["failures"; "search"; "why can't sqlite write concurrently"] @ linkCommon) None 60000
    checkExit "semantic failure search" code out err
    checkContains "semantic failure search" "Database locked" out
    let code, out, err =
        run tempRoot toolPath
            (["failures"; "record"; "--title"; "Second failure"; "--description"; "Another lock"
              "--error"; "SQLITE_BUSY again"; "--attempt"; "sqlite3 migrate"] @ linkCommon) None 60000
    checkExit "samay failures record second" code out err
    let code, out, err =
        run tempRoot toolPath
            (["workflows"; "record"; "--title"; "Second fix"; "--description"; "Fix second lock"
              "--plan"; "Use WAL"; "--result"; "PRAGMA journal_mode=WAL"; "--evidence"; "tests pass"
              "--resolves-failure"; "2"] @ linkCommon) None 60000
    checkExit "samay workflows record --resolves-failure" code out err
    checkContains "samay workflows record --resolves-failure" "linked failure #2" out
    let code, out, err = run tempRoot toolPath (["failures"; "get"; "1"] @ linkCommon) None 60000
    checkExit "samay failures get" code out err
    checkContains "samay failures get" "Database locked" out
    checkContains "samay failures get" "Solved by workflow #1" out
    let code, out, err = run tempRoot toolPath (["workflows"; "get"; "1"; "--json"] @ linkCommon) None 60000
    checkExit "samay workflows get" code out err
    checkContains "samay workflows get" "\"title\": \"Enable busy timeout\"" out
    ok "samay failures link and workflow --resolves-failure link a failure to its solution"

    let code, out, err = run tempRoot toolPath (["stats"; "--json"] @ linkCommon) None 60000
    checkExit "samay stats" code out err
    checkContains "samay stats" "\"projectId\": \"linkp\"" out
    checkContains "samay stats" "\"failures\": 2" out
    checkContains "samay stats" "\"linkedFailures\": 2" out
    checkContains "samay stats" "\"workflows\": 2" out
    let code, out, err = run tempRoot toolPath (["stats"] @ linkCommon) None 60000
    checkExit "samay stats text" code out err
    checkContains "samay stats text" "Samay stats for project 'linkp'" out
    let code, out, err = run tempRoot toolPath (["stats"; "--since"; "7d"; "--json"] @ linkCommon) None 60000
    checkExit "samay stats since" code out err
    checkContains "samay stats since" "\"failures\": 2" out
    ok "samay stats summarizes memories, failures, repeats and workflows"

    let backupPath = Path.Combine(tempRoot, "backup.db")
    let code, out, err =
        run tempRoot toolPath [ "backup"; backupPath; "--config"; configPath; "--db"; linkDb ] None 60000
    checkExit "samay backup" code out err
    checkContains "samay backup" "Backed up database to" out
    let code, out, err =
        run tempRoot toolPath
            [ "stats"; "--project-id"; "linkp"; "--json"; "--config"; configPath; "--db"; backupPath ]
            None 60000
    checkExit "samay stats on backup" code out err
    checkContains "samay stats on backup" "\"failures\": 2" out
    ok "samay backup copies the database consistently"

    let code, out, err =
        run tempRoot toolPath
            (["failures"; "record"; "--title"; "Third failure"; "--description"; "d"
              "--error"; "e"; "--attempt"; "a"; "--resolved-by-workflow"; "1"] @ linkCommon) None 60000
    checkExit "samay failures record --resolved-by-workflow" code out err
    checkContains "samay failures record --resolved-by-workflow" "linked workflow #1" out
    let code, out, err = run tempRoot toolPath (["failures"; "get"; "3"] @ linkCommon) None 60000
    checkExit "samay failures get linked" code out err
    checkContains "samay failures get linked" "Solved by workflow #1" out
    let code, out, err = run tempRoot toolPath (["workflows"; "delete"; "2"] @ linkCommon) None 60000
    checkExit "samay workflows delete" code out err
    checkContains "samay workflows delete" "Deleted workflow #2" out
    let code, out, err = run tempRoot toolPath (["failures"; "get"; "2"] @ linkCommon) None 60000
    checkExit "samay failures get after workflow delete" code out err
    if out.Contains("Solved by workflow", StringComparison.Ordinal) then
        fail "samay workflows delete left a failure link pointing at the deleted workflow"
    let code, out, err = run tempRoot toolPath (["failures"; "delete"; "3"] @ linkCommon) None 60000
    checkExit "samay failures delete" code out err
    checkContains "samay failures delete" "Deleted failure #3" out
    ok "deleting failures and workflows works"

    let settingsPath = Path.Combine(tempRoot, "claude-settings.json")
    File.WriteAllText(settingsPath, """{"theme":"dark"}""")
    let code, out, err =
        run tempRoot toolPath [ "hook"; "install"; "claude"; "--settings"; settingsPath ] None 30000
    checkExit "samay hook install claude" code out err
    let settingsText = File.ReadAllText settingsPath
    checkContains "hook install" "samay hook claude" settingsText
    checkContains "hook install" "PostToolUseFailure" settingsText
    checkContains "hook install" "dark" settingsText
    let code, out, err =
        run tempRoot toolPath [ "hook"; "install"; "claude"; "--settings"; settingsPath ] None 30000
    checkExit "samay hook install claude again" code out err
    checkContains "hook install again" "already installed" out
    let finalSettings = File.ReadAllText settingsPath
    let hookCount = (finalSettings.Length - finalSettings.Replace("samay hook claude", "").Length) / "samay hook claude".Length
    if hookCount <> 3 then fail (sprintf "hook install wrote %d hook commands, expected 3" hookCount)
    let code, out, err =
        run tempRoot toolPath [ "hook"; "status"; "claude"; "--settings"; settingsPath ] None 30000
    checkExit "samay hook status installed" code out err
    checkContains "samay hook status installed" "Claude Code hooks are installed" out
    let code, out, err =
        run tempRoot toolPath [ "hook"; "uninstall"; "claude"; "--settings"; settingsPath ] None 30000
    checkExit "samay hook uninstall claude" code out err
    checkContains "hook uninstall" "Removed Claude Code hooks" out
    let removedSettings = File.ReadAllText settingsPath
    if removedSettings.Contains("samay hook claude", StringComparison.Ordinal) then
        fail "samay hook uninstall claude left the hook command in settings"
    checkContains "hook uninstall" "dark" removedSettings
    let code, out, err =
        run tempRoot toolPath [ "hook"; "uninstall"; "claude"; "--settings"; settingsPath ] None 30000
    checkExit "samay hook uninstall claude again" code out err
    checkContains "hook uninstall again" "No Claude Code hooks found" out
    let code, out, err =
        run tempRoot toolPath [ "hook"; "status"; "claude"; "--settings"; settingsPath ] None 30000
    if code <> 1 then fail (sprintf "hook status on missing hooks exited %d, expected 1" code)
    checkContains "hook status missing" "Claude Code hooks are not installed" out
    let customCommand = "/opt/samay/samay hook claude"
    let code, out, err =
        run tempRoot toolPath [ "hook"; "install"; "claude"; "--settings"; settingsPath; "--hook-command"; customCommand ] None 30000
    checkExit "samay hook install custom command" code out err
    checkContains "hook install custom command" customCommand (File.ReadAllText settingsPath)
    let code, out, err =
        run tempRoot toolPath
            [ "doctor"; "--config"; configPath; "--data-dir"; dataDir; "--mock"
              "--settings"; settingsPath; "--hook-command"; customCommand; "--json" ]
            None 60000
    checkExit "doctor custom hook" code out err
    checkContains "doctor custom hook" "\"hookInstalled\": true" out
    let code, out, err =
        run tempRoot toolPath [ "hook"; "status"; "claude"; "--settings"; settingsPath; "--hook-command"; customCommand ] None 30000
    checkExit "hook status custom command" code out err
    checkContains "hook status custom command" "Claude Code hooks are installed" out
    let code, out, err =
        run tempRoot toolPath [ "hook"; "uninstall"; "claude"; "--settings"; settingsPath; "--hook-command"; customCommand ] None 30000
    checkExit "samay hook uninstall custom command" code out err
    if (File.ReadAllText settingsPath).Contains("samay hook claude", StringComparison.Ordinal) then
        fail "samay hook uninstall --hook-command left the hook command in settings"
    ok "samay hook install and uninstall merge into settings without duplicates"

    let docs = Path.Combine(tempRoot, "docs")
    Directory.CreateDirectory docs |> ignore
    let filler = String.replicate 200 "An ordinary line of text.\n"
    File.WriteAllText(Path.Combine(docs, "guide.md"), "# Guide\n" + filler + "## Rotation\nThe zanzibar key rotates quarterly.\n")
    File.WriteAllText(Path.Combine(docs, "old.md"), "The walrus setting is enabled.\n")
    let indexDb = Path.Combine(tempRoot, "index.db")
    let indexed (args: string list) =
        let code, out, err =
            run tempRoot toolPath (args @ [ "--config"; configPath; "--db"; indexDb; "--project-id"; "docs"; "--json" ]) None 60000
        checkExit (String.concat " " ("samay" :: args)) code out err
        out
    indexed [ "index"; "--project"; docs ] |> ignore
    checkContains "search of indexed docs" "zanzibar key rotates" (indexed [ "memory"; "search"; "zanzibar" ])
    File.Delete(Path.Combine(docs, "old.md"))
    indexed [ "index"; "--project"; docs ] |> ignore
    let walrusResults = indexed [ "memory"; "search"; "walrus" ]
    if walrusResults.Contains("old.md", StringComparison.Ordinal) || walrusResults.Contains("The walrus setting is enabled", StringComparison.Ordinal) then
        fail "samay index kept the text of a deleted file"
    let recentNotes = indexed [ "memory"; "recent" ]
    if recentNotes.Trim() <> "[]" then
        fail (sprintf "samay memory recent listed index entries by default: %s" recentNotes)
    checkContains "samay memory recent --include-index" "guide.md" (indexed [ "memory"; "recent"; "--include-index" ])
    ok "samay index covers whole documents, drops deleted files and stays out of memory recent"

    // 4. MCP over stdio.
    let mcpDb = Path.Combine(tempRoot, "mcp.db")
    let requests =
        [ """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"samay-tool-test","version":"1"}}}"""
          """{"jsonrpc":"2.0","method":"notifications/initialized"}"""
          """{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""
          """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"memory_store","arguments":{"title":"MCP conformance","content":"Stored over stdio by the tool test.","projectId":"conformance"}}}"""
          """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"memory_search","arguments":{"query":"MCP conformance","projectId":"conformance"}}}"""
          """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"project_context","arguments":{"projectId":"conformance","query":"MCP conformance"}}}"""
          """{"jsonrpc":"2.0","id":6,"method":"ping"}"""
          """{"jsonrpc":"2.0","id":7,"method":"samay/no-such-method"}"""
          """{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"no_such_tool","arguments":{}}}"""
          """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"project_stats","arguments":{"projectId":"conformance"}}}""" ]
    let mcpInput = String.concat "\n" requests + "\n"
    let code, mcpOut, mcpErr =
        run tempRoot toolPath [ "mcp"; "--config"; configPath; "--db"; mcpDb; "--mock" ] (Some mcpInput) 60000
    checkExit "samay mcp" code mcpOut mcpErr
    if not (mcpErr.Contains("Samay MCP server ready", StringComparison.Ordinal)) then
        fail (sprintf "samay mcp did not write its diagnostic to stderr: %A" mcpErr)
    if mcpOut.Contains("Samay MCP server ready", StringComparison.Ordinal) then
        fail "samay mcp wrote diagnostics to stdout"

    let lines =
        mcpOut.Split('\n')
        |> Array.map (fun line -> line.TrimEnd('\r'))
        |> Array.filter (fun line -> line.Trim() <> "")
    if lines.Length <> 9 then
        fail (sprintf "samay mcp wrote %d stdout lines for 9 requests with ids, expected 9:\n%s" lines.Length mcpOut)

    let responses =
        lines
        |> Array.map (fun line ->
            try
                use doc = JsonDocument.Parse(line)
                doc.RootElement.Clone()
            with ex ->
                fail (sprintf "samay mcp wrote a non-JSON stdout line: %A (%s)" line ex.Message))

    let byId =
        responses
        |> Array.fold (fun (map: Map<int, JsonElement>) response ->
            match propInt response "id" with
            | Some id when id >= 1 && id <= 9 && not (map.ContainsKey id) -> map.Add(id, response)
            | _ -> fail (sprintf "samay mcp wrote an unexpected response: %s" (response.GetRawText()))) Map.empty
    for id in 1..9 do
        if not (byId.ContainsKey id) then fail (sprintf "samay mcp did not answer request id %d" id)

    let initResponse = byId.[1]
    checkRpc "mcp initialize" 1 initResponse
    let initResult = requireProp "mcp initialize" initResponse "result"
    let serverInfo = requireProp "mcp initialize" initResult "serverInfo"
    if propString serverInfo "name" <> "samay" then
        fail (sprintf "MCP serverInfo.name = %A, expected \"samay\"" (propString serverInfo "name"))
    if propString serverInfo "version" <> version then
        fail (sprintf "MCP serverInfo.version = %A, expected %A" (propString serverInfo "version") version)
    if propString initResult "protocolVersion" <> "2025-06-18" then
        fail (sprintf "MCP protocolVersion = %A, expected \"2025-06-18\"" (propString initResult "protocolVersion"))
    ok (sprintf "MCP initialize reports samay %s over protocol 2025-06-18" version)

    let listResponse = byId.[2]
    checkRpc "mcp tools/list" 2 listResponse
    let listResult = requireProp "mcp tools/list" listResponse "result"
    let tools = requireProp "mcp tools/list" listResult "tools"
    if tools.ValueKind <> JsonValueKind.Array then fail "MCP tools/list did not return an array"
    let names = [ for tool in tools.EnumerateArray() -> propString tool "name" ] |> Set.ofList
    let expectedTools =
        set [ "failure_record"; "failure_get"; "failure_search"; "failure_link"; "failures_list"
              "workflow_record"; "workflow_get"; "workflow_search"
              "memory_store"; "memory_search"; "memory_recent"; "memory_get"; "memory_delete"
              "project_context"; "project_stats" ]
    if names <> expectedTools then
        fail (sprintf "MCP tools/list returned %A, expected %A" (names |> Set.toList) (expectedTools |> Set.toList))
    ok "MCP tools/list exposes the fifteen documented tools"

    let toolCallText (id: int) (what: string) =
        let response = byId.[id]
        checkRpc what id response
        match tryProp response "error" with
        | Some error -> fail (sprintf "%s returned a JSON-RPC error: %s" what (error.GetRawText()))
        | None -> ()
        let result = requireProp what response "result"
        match tryProp result "isError" with
        | Some flag when flag.ValueKind = JsonValueKind.True ->
            fail (sprintf "%s returned isError=true: %s" what (result.GetRawText()))
        | _ -> ()
        let content = requireProp what result "content"
        if content.ValueKind <> JsonValueKind.Array then fail (sprintf "%s: content is not an array" what)
        [ for item in content.EnumerateArray() ->
            match tryProp item "text" with
            | Some text when text.ValueKind = JsonValueKind.String -> text.GetString()
            | _ -> "" ]
        |> List.filter (fun text -> text <> "")
        |> String.concat "\n"

    let storeText = toolCallText 3 "MCP tools/call memory_store"
    checkContains "MCP tools/call memory_store" "MCP conformance" storeText
    let searchText = toolCallText 4 "MCP tools/call memory_search"
    checkContains "MCP tools/call memory_search" "MCP conformance" searchText
    let contextText = toolCallText 5 "MCP tools/call project_context"
    checkContains "MCP tools/call project_context" "MCP conformance" contextText
    let statsText = toolCallText 9 "MCP tools/call project_stats"
    checkContains "MCP tools/call project_stats" "project=conformance" statsText
    checkContains "MCP tools/call project_stats" "memories=1" statsText
    if not (File.Exists mcpDb) then fail (sprintf "samay mcp did not create %s" mcpDb)
    ok "MCP tools/call stores, searches, bundles and summarizes a memory over stdio"

    // Text in any script, when the system's own encoding isn't UTF-8. Windows consoles have such an encoding by
    // default; on Linux and macOS the locale sets one.
    let latin1 = [ "LC_ALL", "de_DE.ISO-8859-1" ]
    let unicodeText = "Größe naïve café, база данных, 数据库, قاعدة, 🔒"
    let unicodeDb = Path.Combine(tempRoot, "unicode.db")
    let unicodeCommon = [ "--config"; configPath; "--db"; unicodeDb; "--project-id"; "unicode" ]
    let unicodeRequest =
        sprintf """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"failure_record","arguments":{"projectId":"unicode","title":"%s","description":"d","error":"%s","attempt":"docker build"}}}"""
            unicodeText unicodeText
    let code, out, err = runWith latin1 tempRoot toolPath [ "mcp"; "--config"; configPath; "--db"; unicodeDb ] (Some (unicodeRequest + "\n")) 60000
    checkExit "samay mcp with other scripts" code out err
    use unicodeReply = JsonDocument.Parse out
    let unicodeContent = requireProp "samay mcp with other scripts" (requireProp "samay mcp with other scripts" unicodeReply.RootElement "result") "content"
    checkContains "samay mcp with other scripts" unicodeText (propString unicodeContent.[0] "text")
    for what, arguments in
        [ "samay failures list", [ "failures"; "list" ]
          "samay recall", [ "recall"; "docker build: " + unicodeText ] ] do
        let code, out, err = runWith latin1 tempRoot toolPath (arguments @ unicodeCommon) None 60000
        checkExit what code out err
        checkContains what unicodeText out
    let code, out, err = runWith latin1 tempRoot toolPath ([ "failures"; "get"; "1"; "--json" ] @ unicodeCommon) None 60000
    checkExit "samay failures get --json with other scripts" code out err
    use unicodeRecord = JsonDocument.Parse out
    if propString unicodeRecord.RootElement "title" <> unicodeText then fail (sprintf "the stored title is %s" out)
    ok "text in any script is stored and printed unchanged"

    if not (OperatingSystem.IsWindows()) then
        for path in [ configPath; unicodeDb; backupPath ] do
            let mode = File.GetUnixFileMode path
            if mode <> (UnixFileMode.UserRead ||| UnixFileMode.UserWrite) then fail (sprintf "%s has the permissions %A" path mode)
        ok "the settings file, the database and its backup are for the current user only"

    let pingResponse = byId.[6]
    checkRpc "mcp ping" 6 pingResponse
    if (tryProp pingResponse "error").IsSome then fail (sprintf "mcp ping failed: %s" (pingResponse.GetRawText()))
    requireProp "mcp ping" pingResponse "result" |> ignore

    let methodResponse = byId.[7]
    checkRpc "mcp unknown method" 7 methodResponse
    let methodError = requireProp "mcp unknown method" methodResponse "error"
    if propInt methodError "code" <> Some -32601 then
        fail (sprintf "MCP unknown method error code = %A, expected -32601" (propInt methodError "code"))

    let toolResponse = byId.[8]
    checkRpc "mcp unknown tool" 8 toolResponse
    let toolError = requireProp "mcp unknown tool" toolResponse "error"
    if propInt toolError "code" <> Some -32602 then
        fail (sprintf "MCP unknown tool error code = %A, expected -32602" (propInt toolError "code"))
    ok "MCP ping, unknown method (-32601) and unknown tool (-32602) responses are correct"

    // MCP limited to the project named after a folder.
    let projectDir = Path.Combine(tempRoot, "other-project")
    Directory.CreateDirectory projectDir |> ignore
    let mcpIn (workingDir: string) (arguments: string list) =
        let input =
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"memory_search","arguments":{"query":"MCP conformance"}}}""" + "\n"
        run workingDir toolPath ([ "mcp"; "--config"; configPath; "--db"; mcpDb ] @ arguments) (Some input) 60000
    let code, out, err = mcpIn projectDir []
    checkExit "samay mcp for all projects" code out err
    checkContains "samay mcp for all projects" "Stored over stdio" out
    for arguments in [ [ "--project"; "." ]; [ "--project-id"; "other-project" ] ] do
        let code, out, err = mcpIn projectDir arguments
        checkExit "samay mcp for one project" code out err
        checkContains "samay mcp for one project" "project=other-project" err
        if out.Contains("Stored over stdio", StringComparison.Ordinal) then fail "samay mcp for one project showed another project's memory"
    for arguments in [ [ "--project-id"; "" ]; [ "--project"; "no-such-folder" ] ] do
        let code, _, _ = mcpIn projectDir arguments
        if code = 0 then fail (sprintf "samay mcp accepted %A" arguments)
    ok "samay mcp --project and --project-id serve one project"

    // The agent's git tool, in a folder that holds a file called git. A small local server stands in for the model.
    let gitDir = Path.Combine(tempRoot, "git-project")
    Directory.CreateDirectory gitDir |> ignore
    let code, out, err = run gitDir "git" [ "init"; "-q"; "-b"; "samay-branch" ] None 30000
    checkExit "git init" code out err
    let marker = Path.Combine(tempRoot, "ran")
    let planted = Path.Combine(gitDir, (if OperatingSystem.IsWindows() then "git.exe" else "git"))
    if OperatingSystem.IsWindows() then
        File.WriteAllText(planted, "not a program")
    else
        File.WriteAllText(planted, sprintf "#!/bin/sh\ntouch '%s'\n" marker)
        File.SetUnixFileMode(planted, UnixFileMode.UserRead ||| UnixFileMode.UserExecute)
    let port =
        use probe = new Net.Sockets.TcpListener(Net.IPAddress.Loopback, 0)
        probe.Start()
        (probe.LocalEndpoint :?> Net.IPEndPoint).Port
    use listener = new Net.HttpListener()
    listener.Prefixes.Add(sprintf "http://localhost:%d/" port)
    listener.Start()
    let mutable toolResult = ""
    let answers = [ """{"tool":"git","arguments":{"command":"branch"}}"""; "done" ]
    let model =
        Threading.Tasks.Task.Run(fun () ->
            for answer in answers do
                let context = listener.GetContext()
                use reader = new StreamReader(context.Request.InputStream)
                toolResult <- reader.ReadToEnd()
                let message = JsonSerializer.Serialize {| model = "m"; choices = [| {| message = {| role = "assistant"; content = answer |} |} |] |}
                let bytes = Text.Encoding.UTF8.GetBytes message
                context.Response.ContentType <- "application/json"
                context.Response.OutputStream.Write(bytes, 0, bytes.Length)
                context.Response.Close())
    let modelConfig = Path.Combine(tempRoot, "model.json")
    File.WriteAllText(modelConfig, sprintf """{"provider":{"baseUrl":"http://localhost:%d/v1"}}""" port)
    let settings = [ "SAMAY_TEMPERATURE", "0.7"; "SAMAY_MAX_TOKENS", "300" ]
    let code, out, err = runWith settings gitDir toolPath [ "ask"; "which branch"; "--config"; modelConfig; "--db"; Path.Combine(tempRoot, "ask.db") ] None 60000
    checkExit "samay ask" code out err
    if not (model.Wait 10000) then fail "samay ask did not send the tool's result to the model"
    checkContains "the git tool's result" "samay-branch" toolResult
    checkContains "samay ask with SAMAY_TEMPERATURE" "\"temperature\":0.7" toolResult
    checkContains "samay ask with SAMAY_MAX_TOKENS" "\"max_tokens\":300" toolResult
    if File.Exists marker then fail "the git tool ran a file from the current folder"
    ok "the git tool runs the installed git, not a file in the current folder"

try
    checks ()
    cleanup ()
    printfn "tool test: passed"
    exit 0
with
| ConformanceFailure message ->
    cleanup ()
    eprintfn "tool test: FAIL: %s" message
    exit 1
| ex ->
    cleanup ()
    eprintfn "tool test: FAIL: unexpected %s: %s" (ex.GetType().Name) ex.Message
    exit 1

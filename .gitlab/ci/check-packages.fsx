// Verifies the NuGet packages produced from Samay.sln and writes SHA256SUMS.
// Usage: dotnet fsi .gitlab/ci/check-packages.fsx <packages-dir>
#r "System.IO.Compression.ZipFile"

open System
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Xml.Linq

exception PackageFailure of string

let fail (message: string) = raise (PackageFailure message)

let rec findRoot (dir: string) =
    if File.Exists(Path.Combine(dir, "Directory.Build.props")) then dir
    else
        let parent = Directory.GetParent dir
        if isNull parent then fail "Directory.Build.props not found above the current directory"
        else findRoot parent.FullName

let args = fsi.CommandLineArgs |> Array.skip 1
let packagesDir =
    if args.Length = 1 then Path.GetFullPath args.[0]
    else
        eprintfn "usage: dotnet fsi .gitlab/ci/check-packages.fsx <packages-dir>"
        exit 2

let root = findRoot (Directory.GetCurrentDirectory())
let props = XDocument.Load(Path.Combine(root, "Directory.Build.props"))

let prop (name: string) =
    props.Descendants()
    |> Seq.tryFind (fun e -> e.Name.LocalName = name)
    |> Option.map (fun e -> e.Value.Trim())
    |> Option.defaultValue ""

let version = prop "Version"
let tfm = prop "TargetFramework"
let license = prop "PackageLicenseExpression"

let libraries =
    [ "Samay.Core"
      "Samay.Memory"
      "Samay.Providers"
      "Samay.Tools"
      "Samay.Agent"
      "Samay.Mcp" ]
let tool = "Samay.Cli"
let packageIds = libraries @ [ tool ]

let expectedFile (id: string) = sprintf "%s.%s.nupkg" id version

let readTextEntry (zip: ZipArchive) (name: string) =
    match zip.Entries |> Seq.tryFind (fun e -> e.FullName.Replace('\\', '/') = name) with
    | None -> fail (sprintf "missing entry %s" name)
    | Some entry ->
        use reader = new StreamReader(entry.Open())
        reader.ReadToEnd()

let checkPackage (id: string) =
    let fileName = expectedFile id
    let path = Path.Combine(packagesDir, fileName)
    if not (File.Exists path) then fail (sprintf "missing package %s" fileName)
    use zip = ZipFile.OpenRead path
    let entries = zip.Entries |> Seq.map (fun e -> e.FullName.Replace('\\', '/')) |> Set.ofSeq
    let nuspecs =
        zip.Entries
        |> Seq.filter (fun e -> e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
        |> Seq.toList
    if nuspecs.Length <> 1 then fail (sprintf "%s: expected one .nuspec, found %d" fileName nuspecs.Length)
    let doc =
        use stream = nuspecs.[0].Open()
        XDocument.Load stream
    let metadata =
        doc.Descendants()
        |> Seq.tryFind (fun e -> e.Name.LocalName = "metadata")
        |> Option.defaultWith (fun () -> fail (sprintf "%s: nuspec has no metadata element" fileName))
    let field (name: string) =
        metadata.Elements()
        |> Seq.tryFind (fun e -> e.Name.LocalName = name)
        |> Option.map (fun e -> e.Value.Trim())
        |> Option.defaultValue ""
    if field "id" <> id then fail (sprintf "%s: nuspec id is %A, expected %A" fileName (field "id") id)
    if field "version" <> version then fail (sprintf "%s: nuspec version is %A, expected %A" fileName (field "version") version)
    if field "license" <> license then fail (sprintf "%s: nuspec license is %A, expected %A" fileName (field "license") license)

    if libraries |> List.contains id then
        let dll = sprintf "lib/%s/%s.dll" tfm id
        if not (entries.Contains dll) then fail (sprintf "%s: missing %s" fileName dll)

    if id = tool then
        let required =
            [ sprintf "tools/%s/any/samay.dll" tfm
              sprintf "tools/%s/any/samay.runtimeconfig.json" tfm
              sprintf "tools/%s/any/samay.deps.json" tfm
              sprintf "tools/%s/any/DotnetToolSettings.xml" tfm ]
            @ (libraries |> List.map (fun lib -> sprintf "tools/%s/any/%s.dll" tfm lib))
        for entry in required do
            if not (entries.Contains entry) then fail (sprintf "%s: missing %s" fileName entry)
        let settings = readTextEntry zip (sprintf "tools/%s/any/DotnetToolSettings.xml" tfm)
        if not (settings.Contains("Name=\"samay\"", StringComparison.Ordinal)) then
            fail (sprintf "%s: DotnetToolSettings.xml does not define the samay command" fileName)
        if not (settings.Contains("EntryPoint=\"samay.dll\"", StringComparison.Ordinal)) then
            fail (sprintf "%s: DotnetToolSettings.xml does not point at samay.dll" fileName)

    printfn "ok  %s" fileName

let sha256 (path: string) =
    use stream = File.OpenRead path
    let hash = SHA256.HashData stream
    Convert.ToHexString(hash).ToLowerInvariant()

let run () =
    if version = "" then fail "Directory.Build.props has no <Version>"
    if tfm = "" then fail "Directory.Build.props has no <TargetFramework>"
    if license = "" then fail "Directory.Build.props has no <PackageLicenseExpression>"
    if not (Directory.Exists packagesDir) then fail (sprintf "packages directory not found: %s" packagesDir)

    let actual = Directory.GetFiles(packagesDir, "*.nupkg") |> Array.map Path.GetFileName |> Set.ofArray
    let expected = packageIds |> List.map expectedFile |> Set.ofList
    if actual <> expected then
        let missing = Set.difference expected actual |> Set.toList
        let unexpected = Set.difference actual expected |> Set.toList
        fail (sprintf "package set differs; missing=%A unexpected=%A" missing unexpected)

    let symbols = Directory.GetFiles(packagesDir, "*.snupkg")
    if symbols.Length > 0 then
        fail (sprintf "unexpected symbol packages: %A" (symbols |> Array.map Path.GetFileName))

    for id in packageIds do
        checkPackage id

    let lines =
        packageIds
        |> List.map (fun id ->
            let name = expectedFile id
            sprintf "%s  %s" (sha256 (Path.Combine(packagesDir, name))) name)
    File.WriteAllLines(Path.Combine(packagesDir, "SHA256SUMS"), lines)
    printfn "package check: %d packages verified; wrote SHA256SUMS" packageIds.Length

try
    run ()
    exit 0
with
| PackageFailure message ->
    eprintfn "package check: FAIL: %s" message
    exit 1
| ex ->
    eprintfn "package check: FAIL: unexpected %s: %s" (ex.GetType().Name) ex.Message
    exit 1

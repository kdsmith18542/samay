namespace Samay.Tools

open System
open System.IO

/// Finds the git repository of a folder and checks that it only leads to files of its own.
module internal GitRepository =

    type Repository = {
        /// The top folder of the working files, as a path relative to the folder git runs in.
        WorkTree: string
        IsBare: bool
    }

    let private comparison =
        if OperatingSystem.IsLinux() then StringComparison.Ordinal else StringComparison.OrdinalIgnoreCase

    let private samePath (a: string) (b: string) = String.Equals(a, b, comparison)

    let private isInside (folder: string) (path: string) =
        samePath folder path
        || path.StartsWith(Path.TrimEndingDirectorySeparator folder + string Path.DirectorySeparatorChar, comparison)

    /// A full path without symbolic links and, on Windows, without short names such as RUNNER~1.
    let private real (path: string) =
        let resolved = Path.TrimEndingDirectorySeparator(Policy.realPath path)
        if not (OperatingSystem.IsWindows() && resolved.Contains '~') then resolved
        else
            let root = Path.GetPathRoot resolved
            resolved.Substring(root.Length).Split('\\', StringSplitOptions.RemoveEmptyEntries)
            |> Array.fold (fun parent name ->
                let longName =
                    if name.Contains '~' && Directory.Exists parent then
                        DirectoryInfo(parent).EnumerateFileSystemInfos name |> Seq.tryHead |> Option.map (fun e -> e.Name)
                    else None
                Path.Combine(parent, defaultArg longName name)) root

    let private exists (path: string) = File.Exists path || Directory.Exists path || not (isNull (FileInfo(path).LinkTarget))

    /// Follow a path as the operating system does: a link before `..` is resolved first.
    let private follow (folder: string) (path: string) =
        let start = if Path.IsPathRooted path then Path.GetPathRoot(Path.GetFullPath path) else folder
        let rest = if Path.IsPathRooted path then path.Substring(Path.GetPathRoot(path).Length) else path
        rest.Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
        |> Array.fold (fun (current: string) part ->
            match part with
            | ".." -> Path.GetDirectoryName current |> Option.ofObj |> Option.defaultValue current
            | _ -> real (Path.Combine(current, part))) (real start)

    /// The path in a `commondir` or `gitdir` file. Git leaves out only the line end.
    let private readPath (folder: string) (file: string) = follow folder (File.ReadAllText(file).TrimEnd('\r', '\n'))

    /// The path in a `.git` file, which starts with "gitdir: ".
    let private readGitFile (folder: string) (file: string) =
        let text = File.ReadAllText(file).TrimEnd('\r', '\n')
        if not (text.StartsWith("gitdir: ", StringComparison.Ordinal)) then raise (IOException "Not a git file")
        follow folder (text.Substring 8)

    // These follow git's own search. Anything git could take for a repository has to match.
    let private isGitFolder folder =
        exists (Path.Combine(folder, "HEAD"))
        && (exists (Path.Combine(folder, "commondir"))
            || exists (Path.Combine(folder, "objects")) && exists (Path.Combine(folder, "refs")))

    /// The top folder, its git folder, and how many levels up it is.
    let rec private find (folder: string) (levels: int) =
        let dotGit = Path.Combine(folder, ".git")
        if File.Exists dotGit then Some (folder, readGitFile folder dotGit, false, levels)
        elif exists (Path.Combine(dotGit, "HEAD")) then Some (folder, real dotGit, false, levels)
        elif isGitFolder folder then Some (folder, folder, true, levels)
        else
            match Path.GetDirectoryName folder with
            | null -> None
            | parent -> find parent (levels + 1)

    /// Parts of a git folder that the inspection commands don't read.
    let private unread = set [ "hooks"; "lfs"; "annex"; "modules"; "worktrees" ]

    /// Check that every link below the git folders, and every object folder they borrow from, stays in `allowed`.
    let private staysInside (allowed: string list) (gitFolders: string list) =
        let isAllowed path = allowed |> List.exists (fun folder -> isInside folder path)
        let visited = Collections.Generic.HashSet<string>()
        let waiting = Collections.Generic.Stack<string>()
        let mutable ok = true
        let visit (folder: string) =
            if not (isAllowed folder) then ok <- false
            elif visited.Add folder then waiting.Push folder
        List.iter visit gitFolders
        while ok && waiting.Count > 0 do
            let folder = waiting.Pop()
            for entry in DirectoryInfo(folder).EnumerateFileSystemInfos() do
                // A name that isn't valid text can't be checked.
                if entry.Name.Contains '\uFFFD' then ok <- false
                elif ok && not (List.contains folder gitFolders && unread.Contains entry.Name) then
                    if not (isNull entry.LinkTarget) then
                        let target = real entry.FullName
                        if Directory.Exists target then visit target
                        elif not (isAllowed target) then ok <- false
                    elif entry :? DirectoryInfo then visit entry.FullName
                    elif entry.Name = "alternates" && Path.GetFileName folder = "info" then
                        let objects = Path.GetDirectoryName folder
                        for line in (File.ReadAllText entry.FullName).Split '\n' do
                            if line.StartsWith '"' then ok <- false
                            elif line <> "" && not (line.StartsWith '#') then visit (real (Path.Combine(objects, line)))
        ok

    /// Find the repository that git would use in `workingDirectory`. None means there is none.
    /// `workTreeSetting` reads the work tree that a git folder's own settings name.
    let locate (workTreeSetting: string -> string option) (workingDirectory: string) : Result<Repository option, string> =
        let refuse = Error "Git inspection is not available here: this repository uses files outside its own folder."
        try
            match find (real workingDirectory) 0 with
            | None -> Ok None
            | Some (top, gitFolder, isBare, levels) ->
                let linkFile = Path.Combine(gitFolder, "gitdir")
                // A linked worktree or a submodule keeps its git folder elsewhere, and that folder names it in return.
                let isOwn =
                    isInside top gitFolder
                    || File.Exists linkFile && samePath (Path.GetDirectoryName(readPath gitFolder linkFile)) top
                       && File.Exists(Path.Combine(top, ".git"))
                    || workTreeSetting gitFolder
                       |> Option.exists (fun path -> samePath (follow gitFolder path) top)
                let commonFile = Path.Combine(gitFolder, "commondir")
                let commonFolder = if exists commonFile then readPath gitFolder commonFile else gitFolder
                let worktrees = Path.GetDirectoryName gitFolder
                let isOwnCommon =
                    samePath commonFolder gitFolder
                    || isInside top commonFolder
                    || Path.GetFileName worktrees = "worktrees" && samePath commonFolder (Path.GetDirectoryName worktrees)
                let folders = List.distinct [ gitFolder; commonFolder ]
                if isOwn && isOwnCommon && staysInside (top :: folders) folders then
                    let workTree = if levels = 0 then "." else String.Join('/', Array.create levels "..")
                    Ok (Some { WorkTree = workTree; IsBare = isBare })
                else refuse
        with :? IOException | :? UnauthorizedAccessException | :? ArgumentException -> refuse

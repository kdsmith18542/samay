namespace Samay.Tools

open System
open System.IO

/// Path confinement helpers. Every filesystem tool resolves paths through this module.
module Policy =

    let private isWithin (rootFull: string) (candidate: string) =
        let normalizedRoot =
            if rootFull.EndsWith(string Path.DirectorySeparatorChar) then rootFull
            else rootFull + string Path.DirectorySeparatorChar
        let comparison =
            if OperatingSystem.IsWindows() then StringComparison.OrdinalIgnoreCase
            else StringComparison.Ordinal
        candidate.Equals(rootFull, comparison) || candidate.StartsWith(normalizedRoot, comparison)

    /// Follow every symbolic link in an absolute path, including links whose target does not exist yet.
    let internal realPath (path: string) : string =
        let separators = [| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |]
        let partsOf (p: string) = p.Split(separators, StringSplitOptions.RemoveEmptyEntries) |> List.ofArray
        let rec walk (current: string) (parts: string list) (links: int) =
            match parts with
            | [] -> current
            | "." :: rest -> walk current rest links
            | ".." :: rest ->
                let parent = Path.GetDirectoryName current
                walk (if isNull parent then current else parent) rest links
            | part :: rest ->
                let next = Path.Combine(current, part)
                match FileInfo(next).LinkTarget with
                | null -> walk next rest links
                | _ when links >= 40 -> raise (IOException "Too many symbolic links")
                | target when Path.IsPathRooted target ->
                    let root = Path.GetPathRoot target
                    walk root (partsOf (target.Substring root.Length) @ rest) (links + 1)
                | target -> walk current (partsOf target @ rest) (links + 1)
        let full = Path.GetFullPath path
        let root = Path.GetPathRoot full
        walk root (partsOf (full.Substring root.Length)) 0

    /// Resolve a model-supplied path inside the workspace root. Returns Error when it escapes the root.
    let resolvePath (root: string) (path: string) : Result<string, string> =
        let root = if String.IsNullOrWhiteSpace root then Directory.GetCurrentDirectory() else root
        if String.IsNullOrWhiteSpace path then Error "Path is required"
        else
            try
                let rootFull = Path.GetFullPath root
                let combined = Path.GetFullPath(Path.Combine(rootFull, path))
                if isWithin rootFull combined && isWithin (realPath rootFull) (realPath combined) then Ok combined
                else Error (sprintf "Path '%s' is outside the project workspace" path)
            with ex -> Error (sprintf "Invalid path '%s': %s" path ex.Message)

    /// Resolve a path and allow it to be equal to any of the supplied roots.
    let resolveWithinRoots (roots: string list) (path: string) : Result<string, string> =
        if List.isEmpty roots then Error "No allowed roots configured"
        elif String.IsNullOrWhiteSpace path then Error "Path is required"
        else
            let full =
                try Some (Path.GetFullPath path)
                with _ -> None
            match full with
            | None -> Error (sprintf "Invalid path '%s'" path)
            | Some candidate ->
                let ok =
                    roots
                    |> List.exists (fun root ->
                        try isWithin (Path.GetFullPath root) candidate
                            && isWithin (realPath root) (realPath candidate)
                        with _ -> false)
                if ok then Ok candidate
                else Error (sprintf "Path '%s' is outside the configured allowed roots" path)

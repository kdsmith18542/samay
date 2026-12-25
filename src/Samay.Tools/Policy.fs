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

    /// Resolve a model-supplied path inside the workspace root. Returns Error when it escapes the root.
    let resolvePath (root: string) (path: string) : Result<string, string> =
        let root = if String.IsNullOrWhiteSpace root then Directory.GetCurrentDirectory() else root
        if String.IsNullOrWhiteSpace path then Error "Path is required"
        else
            try
                let rootFull = Path.GetFullPath root
                let combined = Path.GetFullPath(Path.Combine(rootFull, path))
                if isWithin rootFull combined then Ok combined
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
                        with _ -> false)
                if ok then Ok candidate
                else Error (sprintf "Path '%s' is outside the configured allowed roots" path)

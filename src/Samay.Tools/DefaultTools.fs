namespace Samay.Tools

open Samay.Core

/// Factory for the built-in tool set, filtered by the configured policy.
module DefaultTools =

    let fileTools () : ITool list =
        [
            ReadFileTool() :> ITool
            WriteFileTool() :> ITool
            ListDirTool() :> ITool
            SearchFilesTool() :> ITool
        ]

    let gitTool () : ITool = GitTool() :> ITool

    let shellTool () : ITool = ShellTool() :> ITool

    /// Tools available under the given policy. Write and shell tools are only exposed when allowed.
    let forPolicy (allowWrite: bool) (allowShell: bool) : ITool list =
        let files =
            if allowWrite then fileTools ()
            else
                [
                    ReadFileTool() :> ITool
                    ListDirTool() :> ITool
                    SearchFilesTool() :> ITool
                ]
        let baseTools = files @ [ gitTool () ]
        if allowShell then baseTools @ [ shellTool () ] else baseTools

    /// All tools regardless of policy (execution still enforces ToolContext flags).
    let all () : ITool list = fileTools () @ [ gitTool (); shellTool () ]

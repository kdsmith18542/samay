namespace Samay.CLI

open Samay.CLI

/// Main entry point for Samay CLI
module Program =
    
    [<EntryPoint>]
    let main argv =
        // Use the simple CLI for Phase 1 implementation
        SimpleCLI.run argv

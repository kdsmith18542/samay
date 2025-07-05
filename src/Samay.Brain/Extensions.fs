namespace Samay.Brain

/// Extensions module with utility functions for async operations
module Extensions =
    // Add extension methods or helpers here as needed
    let inline mapAsync (f: 'a -> Async<'b>) (xs: seq<'a>) : Async<'b list> =
        xs |> Seq.map f |> Async.Sequential |> Async.map Array.toList

    // Added extension methods for common async operations
    let inline filterAsync (predicate: 'a -> Async<bool>) (xs: seq<'a>) : Async<'a list> =
        xs
        |> Seq.map (fun x -> async {
            let! keep = predicate x
            return if keep then Some x else None
        })
        |> Async.Sequential
        |> Async.map (Seq.choose id >> Seq.toList)

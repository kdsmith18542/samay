namespace Samay.Api

open System
open System.Security.Cryptography
open System.Text
open Samay.Core

/// API authentication helpers. Non-loopback bind addresses always require authentication.
module Auth =

    let private sha256Hex (s: string) =
        use h = SHA256.Create()
        h.ComputeHash(Encoding.UTF8.GetBytes s)
        |> Array.map (fun b -> b.ToString("x2"))
        |> String.concat ""

    /// Non-reversible fingerprint used in audit logs instead of the raw key.
    let fingerprint (key: string) = (sha256Hex key).Substring(0, 12)

    /// Auth is enforced when explicitly required, when binding beyond loopback,
    /// or whenever API keys are configured.
    let isAuthRequired (config: SamayConfig) =
        config.Server.RequireAuth
        || not (Config.isLoopbackUrl (sprintf "http://%s" config.Server.BindAddress))
        || not config.Server.ApiKeys.IsEmpty

    let extractKey (apiKeyHeader: string) (authorizationHeader: string) : string option =
        if not (String.IsNullOrWhiteSpace apiKeyHeader) then Some (apiKeyHeader.Trim())
        elif not (String.IsNullOrWhiteSpace authorizationHeader)
             && authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) then
            Some (authorizationHeader.Substring(7).Trim())
        else None

    let isValidKey (config: SamayConfig) (key: string option) : bool =
        match key with
        | None -> false
        | Some k ->
            let provided = Encoding.UTF8.GetBytes k
            config.Server.ApiKeys
            |> List.exists (fun valid ->
                let expected = Encoding.UTF8.GetBytes valid
                provided.Length = expected.Length
                && CryptographicOperations.FixedTimeEquals(provided, expected))

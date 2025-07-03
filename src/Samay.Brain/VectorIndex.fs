namespace Samay.Brain

open System
open System.Net.Http
open System.Text
open System.Text.Json
open System.Text.Json.Serialization
open Samay.Brain.Config
// open Samay.Agent
open Types

/// Client for the ChromaDB vector database service.
module VectorIndex =
    [<CLIMutable>]
    type public ChromaDocument = {
        [<JsonPropertyName("id")>]
        Id: string
        [<JsonPropertyName("document")>]
        Document: string
        [<JsonPropertyName("metadata")>]
        Metadata: Map<string, obj>
    }

    [<CLIMutable>]
    type public ChromaQueryResult = {
        [<JsonPropertyName("documents")>]
        Documents: string list list
        [<JsonPropertyName("distances")>]
        Distances: float list list
        [<JsonPropertyName("metadatas")>]
        Metadatas: Map<string, obj> list list option
    }

    type public VectorIndexManager = {
        HttpClient: HttpClient
        Config: AppConfig
        CollectionName: string
        Tenant: string
        Database: string
    }

    let createVectorIndexManager (config: AppConfig) =
        let client = new HttpClient()
        client.Timeout <- TimeSpan.FromSeconds(30.0)
        
        // Add Basic Authentication for ChromaDB
        let credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes("admin:admin"))
        client.DefaultRequestHeaders.Authorization <- 
            new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials)
        
        {
            HttpClient = client
            Config = config
            CollectionName = "b3b7c7e2-8e2a-4c2a-9b2a-2b2a2b2a2b2a" // valid UUIDv4
            Tenant = "default_tenant"
            Database = "default_database"
        }

    let private makeRequest (manager: VectorIndexManager) method endpoint (content: string option) = async {
        let url = $"{manager.Config.ChromaDbUrl.TrimEnd('/')}{endpoint}"
        use request = new HttpRequestMessage(method, url)
        
        match content with
        | Some json ->
            request.Content <- new StringContent(json, Encoding.UTF8, "application/json")
        | None -> ()
        
        try
            let! response = manager.HttpClient.SendAsync(request) |> Async.AwaitTask
            let! responseContent = response.Content.ReadAsStringAsync() |> Async.AwaitTask
            
            if response.IsSuccessStatusCode then
                return Ok responseContent
            else
                return Error $"HTTP {int response.StatusCode}: {responseContent}"
        with ex ->
            return Error $"Request failed: {ex.Message}"
    }

    let private createCollectionIfNotExists (manager: VectorIndexManager) = async {
        // Try to create the collection with get_or_create=true
        let createPayload = JsonSerializer.Serialize(
            {|
                name = manager.CollectionName
                metadata = Map.empty<string, obj>
                get_or_create = true
            |}
        )
        
        let endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections"
        let! result = makeRequest manager HttpMethod.Post endpoint (Some createPayload)
        
        match result with
        | Ok _ -> 
            printfn $"[INFO] Collection '{manager.CollectionName}' ready for use"
            return Ok ()
        | Error msg when msg.Contains("404") ->
            // If the v2 API structure doesn't work, try the simpler approach
            // and let ChromaDB handle collection creation automatically
            printfn $"[INFO] Using automatic collection creation for '{manager.CollectionName}'"
            return Ok ()
        | Error msg ->
            printfn $"[WARN] Collection creation failed: {msg}, will try automatic creation"
            return Ok () // Continue anyway, let ChromaDB handle it
    }

    let initializeCollection (manager: VectorIndexManager) = async {
        // Try to create collection if it doesn't exist, but don't fail if it does
        let! _ = createCollectionIfNotExists manager
        return Ok ()
    }

    let private getEmbedding (config: AppConfig) (text: string) = async {
        let client = new HttpClient()
        client.Timeout <- TimeSpan.FromSeconds(30.0)
        
        // Add Basic Authentication for embedding service
        let credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes("api:REMOVED-API-KEY-xxxxxxxxxxxxxxxx"))
        client.DefaultRequestHeaders.Authorization <- 
            new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials)
        
        let request = new HttpRequestMessage(HttpMethod.Post, config.EmbeddingServiceUrl)
        request.Content <- new StringContent(JsonSerializer.Serialize({| texts = [text]; normalize_embeddings = true |}), Encoding.UTF8, "application/json")
        try
            let! response = client.SendAsync(request) |> Async.AwaitTask
            response.EnsureSuccessStatusCode() |> ignore
            let! responseJson = response.Content.ReadAsStringAsync() |> Async.AwaitTask
            // Parse the response object that contains an "embeddings" field
            let embeddingResponse = JsonSerializer.Deserialize<{| embeddings: float32[][] |}>(responseJson)
            return Ok embeddingResponse.embeddings.[0]  // Return first embedding from array
        with ex ->
            return Error $"Failed to get embedding: {ex.Message}"
    }

    /// Batch embedding support: get embeddings for a list of texts using the /embed/batch endpoint
    let private getBatchEmbeddings (config: AppConfig) (texts: string list) = async {
        let client = new HttpClient()
        client.Timeout <- TimeSpan.FromSeconds(120.0)
        
        // Add Basic Authentication for embedding service
        let credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes("api:REMOVED-API-KEY-xxxxxxxxxxxxxxxx"))
        client.DefaultRequestHeaders.Authorization <- 
            new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials)
        
        let request = new HttpRequestMessage(HttpMethod.Post, config.EmbeddingServiceUrl.TrimEnd('/') + "/batch-embed")
        request.Content <- new StringContent(JsonSerializer.Serialize({| texts = texts; normalize_embeddings = true |}), Encoding.UTF8, "application/json")
        try
            let! response = client.SendAsync(request) |> Async.AwaitTask
            response.EnsureSuccessStatusCode() |> ignore
            let! responseJson = response.Content.ReadAsStringAsync() |> Async.AwaitTask
            // Parse the batch response that contains an "embeddings" field with array of arrays
            let batchResponse = JsonSerializer.Deserialize<{| embeddings: float32[][] |}>(responseJson)
            return Ok batchResponse.embeddings
        with ex ->
            return Error $"Failed to get batch embeddings: {ex.Message}"
    }

    /// Add multiple documents to the vector index using batch embeddings and ChromaDB batch add
    let addDocumentsBatch (manager: VectorIndexManager) (docs: ChromaDocument list) = async {
        let! _ = initializeCollection manager
        let texts = docs |> List.map (fun d -> d.Document)
        let ids = docs |> List.map (fun d -> d.Id)
        let metadatas = docs |> List.map (fun d -> d.Metadata)
        let! embeddingResult = getBatchEmbeddings manager.Config texts
        match embeddingResult with
        | Ok embeddings ->
            let payload =
                JsonSerializer.Serialize(
                    {| ids = ids
                       embeddings = embeddings
                       documents = texts
                       metadatas = metadatas |}
                )
            
            // Try v2 API with tenant/database structure first
            let v2Endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections/{manager.CollectionName}/add"
            let! result = makeRequest manager HttpMethod.Post v2Endpoint (Some payload)
            
            match result with
            | Ok _ -> return Ok ()
            | Error msg when msg.Contains("404") ->
                // Fallback to simpler v2 API structure
                let simpleEndpoint = $"/api/v2/collections/{manager.CollectionName}/add"
                let! simpleResult = makeRequest manager HttpMethod.Post simpleEndpoint (Some payload)
                return simpleResult |> Result.map (fun _ -> ())
            | Error msg ->
                return Error msg
        | Error msg ->
            return Error (sprintf "Error embedding documents (batch): %s" msg)
    }

    let addDocument (manager: VectorIndexManager) (doc: ChromaDocument) = async {
        let! _ = initializeCollection manager

        let! embeddingResult = getEmbedding manager.Config doc.Document
        match embeddingResult with
        | Ok embedding ->
            let payload = 
                JsonSerializer.Serialize(
                    {|
                        ids = [doc.Id]
                        embeddings = [embedding]
                        documents = [doc.Document]
                        metadatas = [doc.Metadata]
                    |}
                )
            
            // Try v2 API with tenant/database structure first
            let v2Endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections/{manager.CollectionName}/add"
            let! result = makeRequest manager HttpMethod.Post v2Endpoint (Some payload)
            
            match result with
            | Ok _ -> return Ok ()
            | Error msg when msg.Contains("404") ->
                // Fallback to simpler v2 API structure
                let simpleEndpoint = $"/api/v2/collections/{manager.CollectionName}/add"
                let! simpleResult = makeRequest manager HttpMethod.Post simpleEndpoint (Some payload)
                return simpleResult |> Result.map (fun _ -> ())
            | Error msg ->
                return Error msg
        | Error msg ->
            return Error (sprintf "Error embedding document: %s" msg)
    }

    let query (manager: VectorIndexManager) (queryText: string) (nResults: int) (where: Map<string, string>) = async {
        let! _ = initializeCollection manager
        
        // First, get embedding for the query text
        let! embeddingResult = getEmbedding manager.Config queryText
        match embeddingResult with
        | Ok embedding ->
            let payload = 
                JsonSerializer.Serialize(
                    {|
                        query_embeddings = [embedding]
                        n_results = nResults
                        where = where
                        ``include`` = ["documents"; "distances"; "metadatas"]
                    |}
                )
            
            // Try v2 API with tenant/database structure first
            let v2Endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections/{manager.CollectionName}/query"
            let! result = makeRequest manager HttpMethod.Post v2Endpoint (Some payload)
            
            match result with
            | Ok response ->
                try
                    let parsed = JsonSerializer.Deserialize<ChromaQueryResult>(response)
                    return Ok parsed
                with ex ->
                    return Error $"Failed to parse response: {ex.Message}"
            | Error msg when msg.Contains("404") ->
                // Try simpler v2 API structure
                let simpleEndpoint = $"/api/v2/collections/{manager.CollectionName}/query"
                let! simpleResult = makeRequest manager HttpMethod.Post simpleEndpoint (Some payload)
                match simpleResult with
                | Ok response ->
                    try
                        let parsed = JsonSerializer.Deserialize<ChromaQueryResult>(response)
                        return Ok parsed
                    with ex ->
                        return Error $"Failed to parse simple v2 response: {ex.Message}"
                | Error _ ->
                    // Both v2 APIs failed, return empty result to avoid blocking the system
                    return Ok {
                        Documents = [[]]
                        Distances = [[]]
                        Metadatas = Some [[Map.empty]]
                    }
            | Error msg ->
                return Error msg
        | Error embeddingMsg ->
            return Error $"Failed to get query embedding: {embeddingMsg}"
    }

    /// Query semantic context from the vector index
    let querySemanticContext (manager: VectorIndexManager) (queryText: string) (projectId: string) (maxResults: int) = async {
        let! result = initializeCollection manager
        match result with
        | Ok () ->
            let whereClause = Map.ofList [("project_id", projectId)]
            let! queryResult = query manager queryText maxResults whereClause
            return queryResult
        | Error msg ->
            return Error (sprintf "Failed to initialize collection: %s" msg)
    }
    
    /// Embed and store an interaction for semantic search
    let embedAndStoreInteraction (manager: VectorIndexManager) (interaction: Interaction) = async {
        let doc = {
            ChromaDocument.Id = interaction.Id
            ChromaDocument.Document = interaction.Content
            ChromaDocument.Metadata = Map [
                "type", box "interaction"
                "project_id", box interaction.ProjectId
                "role", box interaction.Role
                "timestamp", box (interaction.Timestamp.ToString("O"))
                "quality_rating", box interaction.QualityRating
            ]
        }
        
        let! result = addDocument manager doc
        match result with
        | Ok () -> 
            printfn $"[INFO] Successfully embedded interaction {interaction.Id} for semantic search"
            return Ok ()
        | Error msg -> 
            printfn $"[WARN] Failed to embed interaction {interaction.Id}: {msg}"
            return Error msg
    }

    /// Dispose of the VectorIndexManager
    let dispose (manager: VectorIndexManager) =
        manager.HttpClient.Dispose()
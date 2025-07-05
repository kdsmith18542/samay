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

    [<CLIMutable>]
    type public ChromaCollection = {
        [<JsonPropertyName("id")>]
        Id: string
        [<JsonPropertyName("name")>]
        Name: string
        [<JsonPropertyName("metadata")>]
        Metadata: Map<string, obj>
    }

    type public VectorIndexManager = {
        HttpClient: HttpClient
        Config: AppConfig
        CollectionName: string
        CollectionId: string option
        Tenant: string
        Database: string
    }

    let createVectorIndexManager (config: AppConfig) =
        let client = new HttpClient()
        client.Timeout <- TimeSpan.FromSeconds(30.0)
        
        // Remove Basic Authentication for now to test if that's causing issues
        // let credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes("admin:admin"))
        // client.DefaultRequestHeaders.Authorization <- 
        //     new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials)
        
        {
            HttpClient = client
            Config = config
            CollectionName = "samay-brain-fresh" // Use the fresh collection
            CollectionId = None // Will be resolved when needed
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

    let private resolveCollectionId (manager: VectorIndexManager) = async {
        match manager.CollectionId with
        | Some id -> return Ok id
        | None ->
            // Get the collection ID by name
            let endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections"
            let! result = makeRequest manager HttpMethod.Get endpoint None
            
            match result with
            | Ok response ->
                try
                    let collections = JsonSerializer.Deserialize<ChromaCollection list>(response)
                    let targetCollection = collections |> List.tryFind (fun c -> c.Name = manager.CollectionName)
                    match targetCollection with
                    | Some collection -> 
                        return Ok collection.Id
                    | None ->
                        return Error $"Collection '{manager.CollectionName}' not found"
                with ex ->
                    return Error $"Failed to parse collections response: {ex.Message}"
            | Error msg ->
                return Error msg
    }

    let private createCollectionIfNotExists (manager: VectorIndexManager) = async {
        // Try to create the collection with get_or_create=true using v2 API
        let createPayload = JsonSerializer.Serialize(
            {|
                name = manager.CollectionName
                metadata = Map [
                    "description", box "Samay Brain Vector Index Collection"
                    "created_by", box "samay-brain"
                    "version", box "1.0"
                ]
            |}
        )
        
        let endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections"
        let! result = makeRequest manager HttpMethod.Post endpoint (Some createPayload)
        
        match result with
        | Ok _ -> 
            printfn $"[INFO] Collection '{manager.CollectionName}' ready for use"
            return Ok ()
        | Error msg ->
            printfn $"[WARN] Collection creation failed: {msg}, will try to use existing collection"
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
        
        // Authentication temporarily disabled for testing
        // let credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes("api:REMOVED-API-KEY-xxxxxxxxxxxxxxxx"))
        // client.DefaultRequestHeaders.Authorization <- 
        //     new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials)
        
        let request = new HttpRequestMessage(HttpMethod.Post, config.EmbeddingServiceUrl.TrimEnd('/') + "/embed")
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

    /// Batch embedding support: get embeddings for a list of texts using the /batch-embed endpoint
    let private getBatchEmbeddings (config: AppConfig) (texts: string list) = async {
        let client = new HttpClient()
        client.Timeout <- TimeSpan.FromSeconds(120.0)
        
        // Authentication temporarily disabled for testing
        // let credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes("api:REMOVED-API-KEY-xxxxxxxxxxxxxxxx"))
        // client.DefaultRequestHeaders.Authorization <- 
        //     new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials)
        
        let request = new HttpRequestMessage(HttpMethod.Post, config.EmbeddingServiceUrl.TrimEnd('/') + "/batch-embed")
        request.Content <- new StringContent(JsonSerializer.Serialize({| texts = texts; normalize_embeddings = true |}), Encoding.UTF8, "application/json")
        try
            let! response = client.SendAsync(request) |> Async.AwaitTask
            response.EnsureSuccessStatusCode() |> ignore
            let! responseJson = response.Content.ReadAsStringAsync() |> Async.AwaitTask
            // Parse the batch response that returns just the embeddings array
            let embeddings = JsonSerializer.Deserialize<float32[][]>(responseJson)
            return Ok embeddings
        with ex ->
            return Error $"Failed to get batch embeddings: {ex.Message}"
    }

    /// Add multiple documents to the vector index using batch embeddings and ChromaDB batch add
    let addDocumentsBatch (manager: VectorIndexManager) (docs: ChromaDocument list) = async {
        let! _ = initializeCollection manager
        let! collectionId = resolveCollectionId manager
        
        match collectionId with
        | Ok id ->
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
                
                // Use the v2 API endpoint with collection ID
                let endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections/{id}/add"
                let! result = makeRequest manager HttpMethod.Post endpoint (Some payload)
                
                match result with
                | Ok _ -> 
                    printfn $"[INFO] Successfully added {docs.Length} documents to collection {id}"
                    return Ok ()
                | Error msg ->
                    printfn $"[ERROR] Failed to add documents: {msg}"
                    return Error msg
            | Error msg ->
                return Error (sprintf "Error embedding documents (batch): %s" msg)
        | Error msg ->
            return Error (sprintf "Failed to resolve collection ID: %s" msg)
    }

    let addDocument (manager: VectorIndexManager) (doc: ChromaDocument) = async {
        let! _ = initializeCollection manager
        let! collectionId = resolveCollectionId manager
        
        match collectionId with
        | Ok id ->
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
                
                // Use the v2 API endpoint with collection ID
                let endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections/{id}/add"
                let! result = makeRequest manager HttpMethod.Post endpoint (Some payload)
                
                match result with
                | Ok _ -> 
                    printfn $"[INFO] Successfully added document {doc.Id} to collection {id}"
                    return Ok ()
                | Error msg ->
                    printfn $"[ERROR] Failed to add document: {msg}"
                    return Error msg
            | Error msg ->
                return Error (sprintf "Error embedding document: %s" msg)
        | Error msg ->
            return Error (sprintf "Failed to resolve collection ID: %s" msg)
    }

    let query (manager: VectorIndexManager) (queryText: string) (nResults: int) (where: Map<string, string>) = async {
        let! _ = initializeCollection manager
        let! collectionId = resolveCollectionId manager
        
        match collectionId with
        | Ok id ->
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
                
                // Use the v2 API endpoint with collection ID
                let endpoint = $"/api/v2/tenants/{manager.Tenant}/databases/{manager.Database}/collections/{id}/query"
                let! result = makeRequest manager HttpMethod.Post endpoint (Some payload)
                
                match result with
                | Ok response ->
                    try
                        let parsed = JsonSerializer.Deserialize<ChromaQueryResult>(response)
                        return Ok parsed
                    with ex ->
                        return Error $"Failed to parse response: {ex.Message}"
                | Error msg ->
                    return Error msg
            | Error embeddingMsg ->
                return Error $"Failed to get query embedding: {embeddingMsg}"
        | Error msg ->
            return Error (sprintf "Failed to resolve collection ID: %s" msg)
    }

    /// Query semantic context from the vector index
    let querySemanticContext (manager: VectorIndexManager) (queryText: string) (projectId: string) (maxResults: int) = async {
        let! result = initializeCollection manager
        match result with
        | Ok () ->
            // If projectId is empty or "all", do not filter by project
            let isAll = String.IsNullOrWhiteSpace(projectId) || projectId = "all"
            let! queryResult1 =
                if isAll then
                    query manager queryText maxResults Map.empty
                else
                    query manager queryText maxResults (Map.ofList [ ("project_source", projectId) ])
            // If projectId is not empty, also try project_id
            if not isAll then
                let! queryResult2 = query manager queryText maxResults (Map.ofList [ ("project_id", projectId) ])
                // Merge results, avoiding duplicates by document content
                match queryResult1, queryResult2 with
                | Ok r1, Ok r2 ->
                    let docs = (r1.Documents @ r2.Documents) |> List.distinct
                    let dists = (r1.Distances @ r2.Distances) |> List.distinct
                    let metas =
                        match r1.Metadatas, r2.Metadatas with
                        | Some m1, Some m2 -> Some ((m1 @ m2) |> List.distinct)
                        | Some m, None | None, Some m -> Some m
                        | None, None -> None
                    return Ok { Documents = docs; Distances = dists; Metadatas = metas }
                | Ok r, _ | _, Ok r -> return Ok r
                | Error e1, Error e2 -> return Error (e1 + "; " + e2)
            else
                return queryResult1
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
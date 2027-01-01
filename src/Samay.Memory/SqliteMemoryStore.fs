namespace Samay.Memory

open System
open System.IO
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Microsoft.Data.Sqlite
open Samay.Core

/// SQLite implementation of the memory, learning and audit ports.
/// Hybrid search combines cosine similarity over embeddings with lexical coverage.
type SqliteMemoryStore(dbPath: string, embedder: IEmbeddingClient) =

    let connString =
        SqliteConnectionStringBuilder(DataSource = dbPath, Cache = SqliteCacheMode.Shared).ToString()

    let schemaVersion = 6

    let mutable initialized = false
    let initLock = obj()

    let openConn () =
        let conn = new SqliteConnection(connString)
        conn.Open()
        // Wait for other processes (for example the capture hook) instead of failing with "database is locked".
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "PRAGMA busy_timeout=5000;"
        cmd.ExecuteNonQuery() |> ignore
        conn

    let encodeTags (tags: string list) = JsonSerializer.Serialize(tags)

    let decodeTags (s: string) =
        if String.IsNullOrWhiteSpace s then []
        else
            try
                let v = JsonSerializer.Deserialize<string list>(s)
                if isNull (box v) then [] else v
            with _ -> []

    let encodeEmbedding (v: float32 array) : byte[] =
        let bytes = Array.zeroCreate<byte> (v.Length * 4)
        for i in 0 .. v.Length - 1 do
            let b = BitConverter.GetBytes v.[i]
            Buffer.BlockCopy(b, 0, bytes, i * 4, 4)
        bytes

    let decodeEmbedding (bytes: byte[]) : float32 array =
        if isNull bytes then [||]
        else
            let n = bytes.Length / 4
            Array.init n (fun i -> BitConverter.ToSingle(bytes, i * 4))

    let parseDate (s: string) =
        DateTimeOffset.Parse(s, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.RoundtripKind)

    let formatDate (d: DateTimeOffset) = d.ToUniversalTime().ToString("o")

    let ensureInitialized () =
        if not initialized then
            lock initLock (fun () ->
                if not initialized then
                    PrivateFiles.createDirectory (Path.GetDirectoryName(Path.GetFullPath dbPath))
                    // SQLite also accepts names that aren't paths, such as ":memory:" and "file:" addresses.
                    if not (dbPath.StartsWith ':' || dbPath.StartsWith '|' || dbPath.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) then
                        PrivateFiles.prepareDatabase dbPath
                    use conn = openConn ()
                    use cmd = conn.CreateCommand()
                    cmd.CommandText <-
                        """
                        PRAGMA journal_mode=WAL;
                        CREATE TABLE IF NOT EXISTS memories (
                            Id TEXT PRIMARY KEY,
                            ProjectId TEXT NOT NULL,
                            Kind TEXT NOT NULL,
                            Title TEXT NOT NULL,
                            Content TEXT NOT NULL,
                            Tags TEXT NOT NULL,
                            Importance REAL NOT NULL,
                            CreatedAt TEXT NOT NULL,
                            Embedding BLOB
                        );
                        CREATE INDEX IF NOT EXISTS ix_memories_project ON memories(ProjectId);
                        CREATE INDEX IF NOT EXISTS ix_memories_created ON memories(CreatedAt);
                        CREATE TABLE IF NOT EXISTS workflows (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            ProjectId TEXT NOT NULL,
                            Title TEXT NOT NULL,
                            Description TEXT NOT NULL,
                            Plan TEXT NOT NULL,
                            Result TEXT NOT NULL,
                            Tags TEXT NOT NULL,
                            Verified INTEGER NOT NULL,
                            Evidence TEXT NOT NULL DEFAULT '',
                            CreatedAt TEXT NOT NULL,
                            Embedding BLOB
                        );
                        CREATE INDEX IF NOT EXISTS ix_workflows_project ON workflows(ProjectId);
                        CREATE INDEX IF NOT EXISTS ix_workflows_created ON workflows(CreatedAt);
                        CREATE TABLE IF NOT EXISTS failures (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            ProjectId TEXT NOT NULL,
                            Title TEXT NOT NULL,
                            Description TEXT NOT NULL,
                            Error TEXT NOT NULL,
                            Attempt TEXT NOT NULL,
                            CreatedAt TEXT NOT NULL,
                            ResolvedByWorkflowId INTEGER,
                            Embedding BLOB
                        );
                        CREATE INDEX IF NOT EXISTS ix_failures_project ON failures(ProjectId);
                        CREATE INDEX IF NOT EXISTS ix_failures_created ON failures(CreatedAt);
                        CREATE TABLE IF NOT EXISTS audit_events (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Timestamp TEXT NOT NULL,
                            Actor TEXT NOT NULL,
                            Action TEXT NOT NULL,
                            Resource TEXT NOT NULL,
                            Outcome TEXT NOT NULL,
                            Detail TEXT NOT NULL
                        );
                        CREATE TABLE IF NOT EXISTS schema_meta (
                            Key TEXT PRIMARY KEY,
                            Value TEXT NOT NULL
                        );
                        """
                    cmd.ExecuteNonQuery() |> ignore
                    // v1 databases have no Evidence column.
                    use check = conn.CreateCommand()
                    check.CommandText <- "SELECT COUNT(*) FROM pragma_table_info('workflows') WHERE name = 'Evidence'"
                    if Convert.ToInt64(check.ExecuteScalar()) = 0L then
                        use alter = conn.CreateCommand()
                        alter.CommandText <- "ALTER TABLE workflows ADD COLUMN Evidence TEXT NOT NULL DEFAULT ''"
                        alter.ExecuteNonQuery() |> ignore
                    // v2 databases have no link from a failure to the workflow that solved it.
                    use checkFailureLink = conn.CreateCommand()
                    checkFailureLink.CommandText <- "SELECT COUNT(*) FROM pragma_table_info('failures') WHERE name = 'ResolvedByWorkflowId'"
                    if Convert.ToInt64(checkFailureLink.ExecuteScalar()) = 0L then
                        use alter = conn.CreateCommand()
                        alter.CommandText <- "ALTER TABLE failures ADD COLUMN ResolvedByWorkflowId INTEGER"
                        alter.ExecuteNonQuery() |> ignore
                    // v3 databases have no embeddings for workflows and failures.
                    use checkWorkflowEmbedding = conn.CreateCommand()
                    checkWorkflowEmbedding.CommandText <- "SELECT COUNT(*) FROM pragma_table_info('workflows') WHERE name = 'Embedding'"
                    if Convert.ToInt64(checkWorkflowEmbedding.ExecuteScalar()) = 0L then
                        use alter = conn.CreateCommand()
                        alter.CommandText <- "ALTER TABLE workflows ADD COLUMN Embedding BLOB"
                        alter.ExecuteNonQuery() |> ignore
                    use checkFailureEmbedding = conn.CreateCommand()
                    checkFailureEmbedding.CommandText <- "SELECT COUNT(*) FROM pragma_table_info('failures') WHERE name = 'Embedding'"
                    if Convert.ToInt64(checkFailureEmbedding.ExecuteScalar()) = 0L then
                        use alter = conn.CreateCommand()
                        alter.CommandText <- "ALTER TABLE failures ADD COLUMN Embedding BLOB"
                        alter.ExecuteNonQuery() |> ignore
                    // Before v6 the embeddings of captured failures included the hook's fixed wording.
                    // They are cleared here and computed again when they are next needed.
                    use readVersion = conn.CreateCommand()
                    readVersion.CommandText <- "SELECT CAST(Value AS INTEGER) FROM schema_meta WHERE Key = 'version'"
                    let version = readVersion.ExecuteScalar()
                    if not (isNull version) && Convert.ToInt64 version < 6L then
                        use clear = conn.CreateCommand()
                        clear.CommandText <- "UPDATE failures SET Embedding = NULL WHERE Title LIKE $title AND Description LIKE $description"
                        clear.Parameters.AddWithValue("$title", CapturedFailure.titlePrefix + "%") |> ignore
                        clear.Parameters.AddWithValue("$description", CapturedFailure.descriptionPrefix + "%") |> ignore
                        clear.ExecuteNonQuery() |> ignore
                    use cmd2 = conn.CreateCommand()
                    cmd2.CommandText <- sprintf "INSERT OR REPLACE INTO schema_meta (Key, Value) VALUES ('version', '%d')" schemaVersion
                    cmd2.ExecuteNonQuery() |> ignore
                    initialized <- true)

    let readMemory (reader: SqliteDataReader) : MemoryRecord =
        {
            Id = reader.GetString 0
            ProjectId = reader.GetString 1
            Kind = reader.GetString 2
            Title = reader.GetString 3
            Content = reader.GetString 4
            Tags = decodeTags (reader.GetString 5)
            Importance = reader.GetDouble 6
            CreatedAt = parseDate (reader.GetString 7)
        }

    let readWorkflow (reader: SqliteDataReader) : WorkflowRecord =
        let evidence = reader.GetString 9
        {
            Id = reader.GetInt64 0
            ProjectId = reader.GetString 1
            Title = reader.GetString 2
            Description = reader.GetString 3
            Plan = reader.GetString 4
            Result = reader.GetString 5
            Tags = decodeTags (reader.GetString 6)
            // Rows written before evidence was required are not treated as verified.
            Verified = reader.GetInt64 7 <> 0L && not (String.IsNullOrWhiteSpace evidence)
            Evidence = evidence
            CreatedAt = parseDate (reader.GetString 8)
        }

    let readFailure (reader: SqliteDataReader) : FailureRecord =
        {
            Id = reader.GetInt64 0
            ProjectId = reader.GetString 1
            Title = reader.GetString 2
            Description = reader.GetString 3
            Error = reader.GetString 4
            Attempt = reader.GetString 5
            CreatedAt = parseDate (reader.GetString 6)
            ResolvedByWorkflowId = if reader.IsDBNull 7 then None else Some (reader.GetInt64 7)
        }

    let readAudit (reader: SqliteDataReader) : AuditEvent =
        {
            Timestamp = parseDate (reader.GetString 0)
            Actor = reader.GetString 1
            Action = reader.GetString 2
            Resource = reader.GetString 3
            Outcome = reader.GetString 4
            Detail = reader.GetString 5
        }

    let normalize (record: MemoryRecord) : MemoryRecord =
        {
            record with
                Id = if String.IsNullOrWhiteSpace record.Id then Guid.NewGuid().ToString("N") else record.Id
                Kind = if String.IsNullOrWhiteSpace record.Kind then "note" else record.Kind
                Title = SecretRedaction.redact record.Title
                Content = SecretRedaction.redact record.Content
                Tags = record.Tags |> List.map SecretRedaction.redact
                CreatedAt = if record.CreatedAt = DateTimeOffset.MinValue then DateTimeOffset.UtcNow else record.CreatedAt
        }

    let workflowEmbeddingText (workflow: WorkflowRecord) =
        String.concat "\n" [ workflow.Title; workflow.Description; workflow.Plan; workflow.Result; String.concat " " workflow.Tags; workflow.Evidence ]

    let exitCodeLine = Regex(@"^\s*Exit code -?\d+[ \t]*\r?$", RegexOptions.IgnoreCase ||| RegexOptions.Multiline)

    /// Text that says what failed. The capture hook's fixed wording is left out, because it would make
    /// unrelated commands look alike.
    let failureEmbeddingText (failure: FailureRecord) =
        if CapturedFailure.isCaptured failure then
            failure.Attempt + "\n" + exitCodeLine.Replace(failure.Error, "").Trim()
        else
            String.concat "\n" [ failure.Title; failure.Description; failure.Error; failure.Attempt ]

    let writeMemoryAsync (conn: SqliteConnection) (tx: SqliteTransaction) (stored: MemoryRecord) (embedding: float32 array) (ct: CancellationToken) : Task<unit> = task {
        use cmd = conn.CreateCommand()
        cmd.Transaction <- tx
        cmd.CommandText <-
            "INSERT OR REPLACE INTO memories (Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt, Embedding) VALUES ($id, $project, $kind, $title, $content, $tags, $importance, $created, $embedding)"
        cmd.Parameters.AddWithValue("$id", stored.Id) |> ignore
        cmd.Parameters.AddWithValue("$project", stored.ProjectId) |> ignore
        cmd.Parameters.AddWithValue("$kind", stored.Kind) |> ignore
        cmd.Parameters.AddWithValue("$title", stored.Title) |> ignore
        cmd.Parameters.AddWithValue("$content", stored.Content) |> ignore
        cmd.Parameters.AddWithValue("$tags", encodeTags stored.Tags) |> ignore
        cmd.Parameters.AddWithValue("$importance", stored.Importance) |> ignore
        cmd.Parameters.AddWithValue("$created", formatDate stored.CreatedAt) |> ignore
        cmd.Parameters.AddWithValue("$embedding", box (encodeEmbedding embedding)) |> ignore
        let! _ = cmd.ExecuteNonQueryAsync(ct)
        return ()
    }

    let persistEmbeddingsAsync (conn: SqliteConnection) (table: string) (updates: (int64 * float32 array) list) (ct: CancellationToken) : Task<unit> = task {
        if not updates.IsEmpty then
            try
                use tx = conn.BeginTransaction()
                for id, vector in updates do
                    use cmd = conn.CreateCommand()
                    cmd.Transaction <- tx
                    cmd.CommandText <- sprintf "UPDATE %s SET Embedding = $embedding WHERE Id = $id" table
                    cmd.Parameters.AddWithValue("$embedding", box (encodeEmbedding vector)) |> ignore
                    cmd.Parameters.AddWithValue("$id", id) |> ignore
                    let! _ = cmd.ExecuteNonQueryAsync(ct)
                    ()
                do! tx.CommitAsync(ct)
            with _ -> ()
    }

    member private _.EmbedOneAsync(text: string, ct: CancellationToken) : Task<float32 array> = task {
        if String.IsNullOrWhiteSpace text then return [||]
        else
            try
                let! vectors = embedder.EmbedAsync([ text ], ct)
                return match vectors with
                       | v :: _ -> v
                       | [] -> [||]
            with _ -> return [||]
    }

    /// The newest failures and workflows of one project, for recall. Reads only: a missing database stays missing,
    /// and a busy one is waited for only briefly.
    member _.ReadForRecallAsync(projectId: string, limit: int, ct: CancellationToken) : Task<RecallSource<FailureRecord> list * RecallSource<WorkflowRecord> list> = task {
        if not (File.Exists dbPath) then return [], []
        else
            let readOnly = SqliteConnectionStringBuilder(DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly).ToString()
            let connect () =
                let conn = new SqliteConnection(readOnly)
                conn.Open()
                use cmd = conn.CreateCommand()
                cmd.CommandText <- "PRAGMA busy_timeout=500;"
                cmd.ExecuteNonQuery() |> ignore
                conn
            let isCurrent =
                use conn = connect ()
                use cmd = conn.CreateCommand()
                cmd.CommandText <- "SELECT Value FROM schema_meta WHERE Key = 'version'"
                match cmd.ExecuteScalar() with
                | :? string as version ->
                    match Int32.TryParse version with
                    | true, n -> n >= schemaVersion
                    | _ -> false
                | _ -> false
            // A database from an older version is upgraded once, as by every other command.
            if not isCurrent then ensureInitialized ()
            let comparable = embedder :? LocalEmbeddingClient
            use conn = connect ()
            let read (columns: string) (table: string) (embeddingColumn: int) (readRecord: SqliteDataReader -> 'T) (textOf: 'T -> string) : Task<RecallSource<'T> list> = task {
                use cmd = conn.CreateCommand()
                cmd.CommandText <- sprintf "SELECT %s, Embedding FROM %s WHERE ProjectId = $project ORDER BY Id DESC LIMIT $limit" columns table
                cmd.Parameters.AddWithValue("$project", projectId) |> ignore
                cmd.Parameters.AddWithValue("$limit", limit) |> ignore
                use! reader = cmd.ExecuteReaderAsync(ct)
                let rows = ResizeArray<RecallSource<'T>>()
                while reader.Read() do
                    ct.ThrowIfCancellationRequested()
                    let record = readRecord reader
                    let vector =
                        if comparable && not (reader.IsDBNull embeddingColumn) then decodeEmbedding (reader.GetFieldValue<byte[]> embeddingColumn)
                        else [||]
                    rows.Add { Record = record; Text = textOf record; Vector = vector }
                return List.ofSeq rows
            }
            let! failures = read "Id, ProjectId, Title, Description, Error, Attempt, CreatedAt, ResolvedByWorkflowId" "failures" 8 readFailure failureEmbeddingText
            let! workflows = read "Id, ProjectId, Title, Description, Plan, Result, Tags, Verified, CreatedAt, Evidence" "workflows" 10 readWorkflow workflowEmbeddingText
            return failures, workflows
    }

    member _.DbPath = dbPath

    // -------------------- IMemoryStore --------------------

    interface IMemoryStore with
        member _.InitializeAsync(_ct) =
            ensureInitialized ()
            Task.FromResult(())

        member this.StoreAsync(record, ct) = task {
            ensureInitialized ()
            let stored = normalize record
            let! embedding = this.EmbedOneAsync(stored.Title + "\n" + stored.Content, ct)
            use conn = openConn ()
            do! writeMemoryAsync conn null stored embedding ct
            return stored
        }

        member _.GetAsync(id, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <- "SELECT Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt, Embedding FROM memories WHERE Id = $id"
            cmd.Parameters.AddWithValue("$id", id) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            if reader.Read() then return Some (readMemory reader) else return None
        }

        member this.SearchAsync(query, ct) = task {
            ensureInitialized ()
            let limit = if query.Limit > 0 then query.Limit else 10
            let queryTokens = Text.queryTokens query.Query
            let! qvec = this.EmbedOneAsync(query.Query, ct)
            let rows = ResizeArray<MemoryRecord * float32 array>()
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            let filters = ResizeArray<string>()
            if query.ProjectId.IsSome then filters.Add "ProjectId = $project"
            if query.Kind.IsSome then filters.Add "Kind = $kind"
            let where = if filters.Count > 0 then " WHERE " + String.concat " AND " filters else ""
            cmd.CommandText <- "SELECT Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt, Embedding FROM memories" + where
            match query.ProjectId with
            | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
            | None -> ()
            match query.Kind with
            | Some k -> cmd.Parameters.AddWithValue("$kind", k) |> ignore
            | None -> ()
            use! reader = cmd.ExecuteReaderAsync(ct)
            while reader.Read() do
                let record = readMemory reader
                let emb = if reader.IsDBNull 8 then [||] else decodeEmbedding (reader.GetFieldValue<byte[]>(8))
                rows.Add(record, emb)
            let blankQuery = String.IsNullOrWhiteSpace query.Query
            let hits =
                rows
                |> Seq.map (fun (record, emb) ->
                    let lex =
                        if queryTokens.IsEmpty then 0.0
                        else Text.coverage queryTokens (record.Title + " " + record.Content + " " + String.concat " " record.Tags)
                    let cos =
                        if qvec.Length > 0 && emb.Length = qvec.Length then Vectors.cosine qvec emb
                        else 0.0
                    let score =
                        if blankQuery then record.Importance
                        elif cos > 0.0 then 0.6 * cos + 0.4 * lex + 0.05 * record.Importance
                        else 0.7 * lex + 0.05 * record.Importance
                    record, score, lex, cos)
                |> Seq.filter (fun (_, _, lex, cos) -> blankQuery || lex > 0.0 || cos > 0.05)
                |> Seq.sortByDescending (fun (_, score, _, _) -> score)
                |> Seq.truncate limit
                |> Seq.map (fun (record, score, lex, cos) ->
                    { Record = record
                      Score = score
                      MatchedBy = if cos > 0.0 && lex > 0.0 then "hybrid" elif cos > 0.0 then "vector" else "lexical" })
                |> List.ofSeq
            return hits
        }

        member _.RecentAsync(projectId, limit, ct) = task {
            ensureInitialized ()
            let limit = if limit > 0 then limit else 20
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            let filter = if projectId.IsSome then " WHERE ProjectId = $project" else ""
            cmd.CommandText <- "SELECT Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt, Embedding FROM memories" + filter + " ORDER BY CreatedAt DESC LIMIT $limit"
            match projectId with
            | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
            | None -> ()
            cmd.Parameters.AddWithValue("$limit", limit) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            let results = ResizeArray<MemoryRecord>()
            while reader.Read() do
                results.Add(readMemory reader)
            return List.ofSeq results
        }

        member _.RecentExcludingKindsAsync(projectId, excludeKinds, limit, ct) = task {
            ensureInitialized ()
            let limit = if limit > 0 then limit else 20
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            let clauses = ResizeArray<string>()
            if projectId.IsSome then clauses.Add "ProjectId = $project"
            for index, kind in List.indexed (List.distinct excludeKinds) do
                let name = sprintf "$kind%d" index
                clauses.Add (sprintf "Kind <> %s" name)
                cmd.Parameters.AddWithValue(name, kind) |> ignore
            let where = if clauses.Count > 0 then " WHERE " + String.concat " AND " clauses else ""
            cmd.CommandText <- "SELECT Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt FROM memories" + where + " ORDER BY CreatedAt DESC LIMIT $limit"
            match projectId with
            | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
            | None -> ()
            cmd.Parameters.AddWithValue("$limit", limit) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            let results = ResizeArray<MemoryRecord>()
            while reader.Read() do
                results.Add(readMemory reader)
            return List.ofSeq results
        }

        member _.RecentFilteredAsync(projectId, kind, excludeKinds, limit, ct) = task {
            ensureInitialized ()
            let limit = if limit > 0 then limit else 20
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            let clauses = ResizeArray<string>()
            if projectId.IsSome then clauses.Add "ProjectId = $project"
            match kind with
            | Some value when not (String.IsNullOrWhiteSpace value) ->
                clauses.Add "Kind = $kind"
                cmd.Parameters.AddWithValue("$kind", value.Trim()) |> ignore
            | _ -> ()
            for index, excluded in List.indexed (List.distinct excludeKinds) do
                let name = sprintf "$kind%d" index
                clauses.Add (sprintf "Kind <> %s" name)
                cmd.Parameters.AddWithValue(name, excluded) |> ignore
            let where = if clauses.Count > 0 then " WHERE " + String.concat " AND " clauses else ""
            cmd.CommandText <- "SELECT Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt FROM memories" + where + " ORDER BY CreatedAt DESC LIMIT $limit"
            match projectId with
            | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
            | None -> ()
            cmd.Parameters.AddWithValue("$limit", limit) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            let results = ResizeArray<MemoryRecord>()
            while reader.Read() do
                results.Add(readMemory reader)
            return List.ofSeq results
        }

        member _.DeleteAsync(id, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <- "DELETE FROM memories WHERE Id = $id"
            cmd.Parameters.AddWithValue("$id", id) |> ignore
            let! affected = cmd.ExecuteNonQueryAsync(ct)
            return affected > 0
        }

        member _.ListByKindAsync(projectId, kinds, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            let results = ResizeArray<MemoryRecord>()
            for kind in List.distinct kinds do
                use cmd = conn.CreateCommand()
                cmd.CommandText <- "SELECT Id, ProjectId, Kind, Title, Content, Tags, Importance, CreatedAt FROM memories WHERE ProjectId = $project AND Kind = $kind"
                cmd.Parameters.AddWithValue("$project", projectId) |> ignore
                cmd.Parameters.AddWithValue("$kind", kind) |> ignore
                use! reader = cmd.ExecuteReaderAsync(ct)
                while reader.Read() do
                    results.Add(readMemory reader)
            return List.ofSeq results
        }

        member this.ApplyAsync(upserts, deleteIds, ct) = task {
            ensureInitialized ()
            // Embeddings may come from a slow server, so they are ready before the write lock is taken.
            let prepared = ResizeArray<MemoryRecord * float32 array>()
            for record in upserts do
                ct.ThrowIfCancellationRequested()
                let stored = normalize record
                let! embedding = this.EmbedOneAsync(stored.Title + "\n" + stored.Content, ct)
                prepared.Add(stored, embedding)
            use conn = openConn ()
            use tx = conn.BeginTransaction()
            for id in deleteIds do
                use cmd = conn.CreateCommand()
                cmd.Transaction <- tx
                cmd.CommandText <- "DELETE FROM memories WHERE Id = $id"
                cmd.Parameters.AddWithValue("$id", id) |> ignore
                let! _ = cmd.ExecuteNonQueryAsync(ct)
                ()
            for stored, embedding in prepared do
                do! writeMemoryAsync conn tx stored embedding ct
            do! tx.CommitAsync(ct)
        }

    // -------------------- ILearningStore --------------------

    interface ILearningStore with
        member this.RecordWorkflowAsync(workflow, ct) = task {
            ensureInitialized ()
            let evidence =
                if isNull workflow.Evidence then ""
                else SecretRedaction.redact (workflow.Evidence.Trim())
            let stored = {
                workflow with
                    Title = SecretRedaction.redact workflow.Title
                    Description = SecretRedaction.redact workflow.Description
                    Plan = SecretRedaction.redact workflow.Plan
                    Result = SecretRedaction.redact workflow.Result
                    Tags = workflow.Tags |> List.map SecretRedaction.redact
                    Evidence = evidence
                    Verified = workflow.Verified && not (String.IsNullOrWhiteSpace evidence)
                    CreatedAt = if workflow.CreatedAt = DateTimeOffset.MinValue then DateTimeOffset.UtcNow else workflow.CreatedAt
            }
            let! embedding = this.EmbedOneAsync(workflowEmbeddingText stored, ct)
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <-
                "INSERT INTO workflows (ProjectId, Title, Description, Plan, Result, Tags, Verified, Evidence, CreatedAt, Embedding) VALUES ($project, $title, $description, $plan, $result, $tags, $verified, $evidence, $created, $embedding); SELECT last_insert_rowid();"
            cmd.Parameters.AddWithValue("$project", stored.ProjectId) |> ignore
            cmd.Parameters.AddWithValue("$title", stored.Title) |> ignore
            cmd.Parameters.AddWithValue("$description", stored.Description) |> ignore
            cmd.Parameters.AddWithValue("$plan", stored.Plan) |> ignore
            cmd.Parameters.AddWithValue("$result", stored.Result) |> ignore
            cmd.Parameters.AddWithValue("$tags", encodeTags stored.Tags) |> ignore
            cmd.Parameters.AddWithValue("$verified", if stored.Verified then 1 else 0) |> ignore
            cmd.Parameters.AddWithValue("$evidence", stored.Evidence) |> ignore
            cmd.Parameters.AddWithValue("$created", formatDate stored.CreatedAt) |> ignore
            cmd.Parameters.AddWithValue("$embedding", box (encodeEmbedding embedding)) |> ignore
            let! newId = cmd.ExecuteScalarAsync(ct)
            return { stored with Id = Convert.ToInt64 newId }
        }

        member this.SearchWorkflowsAsync(query, projectId, limit, ct) = task {
            ensureInitialized ()
            let limit = if limit > 0 then limit else 10
            let blankQuery = String.IsNullOrWhiteSpace query
            let queryTokens = Text.queryTokens query
            let querySet = Set.ofList queryTokens
            let! queryVector = if blankQuery then Task.FromResult [||] else this.EmbedOneAsync(query, ct)
            use conn = openConn ()
            let! rows = task {
                use cmd = conn.CreateCommand()
                let filter = if projectId.IsSome then " WHERE ProjectId = $project" else ""
                cmd.CommandText <- "SELECT Id, ProjectId, Title, Description, Plan, Result, Tags, Verified, CreatedAt, Evidence, Embedding FROM workflows" + filter + " ORDER BY Id DESC"
                match projectId with
                | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
                | None -> ()
                use! reader = cmd.ExecuteReaderAsync(ct)
                let list = ResizeArray<WorkflowRecord * float32 array>()
                while reader.Read() do
                    let workflow = readWorkflow reader
                    let embedding = if reader.IsDBNull 10 then [||] else decodeEmbedding (reader.GetFieldValue<byte[]>(10))
                    list.Add(workflow, embedding)
                return List.ofSeq list
            }
            let prepared = ResizeArray<WorkflowRecord * float32 array>()
            let updates = ResizeArray<int64 * float32 array>()
            for workflow, embedding in rows do
                let! vector = task {
                    if blankQuery || queryVector.Length = 0 || embedding.Length = queryVector.Length then
                        return embedding
                    else
                        return! this.EmbedOneAsync(workflowEmbeddingText workflow, ct)
                }
                if queryVector.Length > 0 && embedding.Length <> queryVector.Length && vector.Length = queryVector.Length then
                    updates.Add(workflow.Id, vector)
                prepared.Add(workflow, vector)
            if updates.Count > 0 then
                do! persistEmbeddingsAsync conn "workflows" (List.ofSeq updates) ct
            let hits =
                prepared
                |> Seq.map (fun (workflow, embedding) ->
                    let doc = workflowEmbeddingText workflow
                    let lex =
                        if blankQuery then 0.0
                        else 0.5 * Text.jaccard querySet (Text.tokenSet doc) + 0.5 * Text.coverage queryTokens doc
                    let cos =
                        if queryVector.Length > 0 && embedding.Length = queryVector.Length then Vectors.cosine queryVector embedding
                        else 0.0
                    let score =
                        if blankQuery then 1.0
                        elif cos > 0.0 then 0.6 * cos + 0.4 * lex
                        else 0.7 * lex
                    workflow, score, lex, cos)
                |> Seq.filter (fun (_, _, lex, cos) -> blankQuery || lex > 0.0 || cos > 0.15)
                |> Seq.sortByDescending (fun (_, score, _, _) -> score)
                |> Seq.truncate limit
                |> Seq.map (fun (workflow, _, _, _) -> workflow)
                |> List.ofSeq
            return hits
        }

        member _.GetWorkflowAsync(id, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <- "SELECT Id, ProjectId, Title, Description, Plan, Result, Tags, Verified, CreatedAt, Evidence FROM workflows WHERE Id = $id"
            cmd.Parameters.AddWithValue("$id", id) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            if reader.Read() then return Some (readWorkflow reader) else return None
        }

        member this.RecordFailureAsync(failure, ct) = task {
            ensureInitialized ()
            let stored = {
                failure with
                    Title = SecretRedaction.redact failure.Title
                    Description = SecretRedaction.redact failure.Description
                    Error = SecretRedaction.redact failure.Error
                    Attempt = SecretRedaction.redact failure.Attempt
                    CreatedAt = if failure.CreatedAt = DateTimeOffset.MinValue then DateTimeOffset.UtcNow else failure.CreatedAt
            }
            let! embedding = this.EmbedOneAsync(failureEmbeddingText stored, ct)
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <-
                "INSERT INTO failures (ProjectId, Title, Description, Error, Attempt, CreatedAt, ResolvedByWorkflowId, Embedding) VALUES ($project, $title, $description, $error, $attempt, $created, $resolved, $embedding); SELECT last_insert_rowid();"
            cmd.Parameters.AddWithValue("$project", stored.ProjectId) |> ignore
            cmd.Parameters.AddWithValue("$title", stored.Title) |> ignore
            cmd.Parameters.AddWithValue("$description", stored.Description) |> ignore
            cmd.Parameters.AddWithValue("$error", stored.Error) |> ignore
            cmd.Parameters.AddWithValue("$attempt", stored.Attempt) |> ignore
            cmd.Parameters.AddWithValue("$created", formatDate stored.CreatedAt) |> ignore
            cmd.Parameters.AddWithValue("$resolved", (match stored.ResolvedByWorkflowId with Some id -> box id | None -> box DBNull.Value)) |> ignore
            cmd.Parameters.AddWithValue("$embedding", box (encodeEmbedding embedding)) |> ignore
            let! newId = cmd.ExecuteScalarAsync(ct)
            return { stored with Id = Convert.ToInt64 newId }
        }

        member this.SearchFailuresAsync(query, projectId, limit, ct) = task {
            ensureInitialized ()
            let limit = if limit > 0 then limit else 10
            let queryTokens = Text.queryTokens query
            let querySet = Set.ofList queryTokens
            let! queryVector = if String.IsNullOrWhiteSpace query then Task.FromResult [||] else this.EmbedOneAsync(query, ct)
            use conn = openConn ()
            let! rows = task {
                use cmd = conn.CreateCommand()
                let filter = if projectId.IsSome then " WHERE ProjectId = $project" else ""
                cmd.CommandText <- "SELECT Id, ProjectId, Title, Description, Error, Attempt, CreatedAt, ResolvedByWorkflowId, Embedding FROM failures" + filter + " ORDER BY Id DESC"
                match projectId with
                | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
                | None -> ()
                use! reader = cmd.ExecuteReaderAsync(ct)
                let list = ResizeArray<FailureRecord * float32 array>()
                while reader.Read() do
                    let failure = readFailure reader
                    let embedding = if reader.IsDBNull 8 then [||] else decodeEmbedding (reader.GetFieldValue<byte[]>(8))
                    list.Add(failure, embedding)
                return List.ofSeq list
            }
            let prepared = ResizeArray<FailureRecord * float32 array>()
            let updates = ResizeArray<int64 * float32 array>()
            for failure, embedding in rows do
                let! vector = task {
                    if queryVector.Length = 0 || embedding.Length = queryVector.Length then
                        return embedding
                    else
                        return! this.EmbedOneAsync(failureEmbeddingText failure, ct)
                }
                if queryVector.Length > 0 && embedding.Length <> queryVector.Length && vector.Length = queryVector.Length then
                    updates.Add(failure.Id, vector)
                prepared.Add(failure, vector)
            if updates.Count > 0 then
                do! persistEmbeddingsAsync conn "failures" (List.ofSeq updates) ct
            let hits =
                prepared
                |> Seq.map (fun (failure, embedding) ->
                    let doc = failureEmbeddingText failure
                    let lex = 0.5 * Text.jaccard querySet (Text.tokenSet doc) + 0.5 * Text.coverage queryTokens doc
                    let cos =
                        if queryVector.Length > 0 && embedding.Length = queryVector.Length then Vectors.cosine queryVector embedding
                        else 0.0
                    let score =
                        if cos > 0.0 then 0.6 * cos + 0.4 * lex
                        else 0.7 * lex
                    failure, score, lex, cos)
                |> Seq.filter (fun (_, _, lex, cos) -> lex > 0.0 || cos > 0.15)
                |> Seq.sortByDescending (fun (_, score, _, _) -> score)
                |> Seq.truncate limit
                |> Seq.map (fun (failure, _, _, _) -> failure)
                |> List.ofSeq
            return hits
        }

        member _.ListFailuresAsync(projectId, limit, ct) = task {
            ensureInitialized ()
            let limit = if limit > 0 then limit else 20
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            let filter = if projectId.IsSome then " WHERE ProjectId = $project" else ""
            cmd.CommandText <- "SELECT Id, ProjectId, Title, Description, Error, Attempt, CreatedAt, ResolvedByWorkflowId FROM failures" + filter + " ORDER BY Id DESC LIMIT $limit"
            match projectId with
            | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
            | None -> ()
            cmd.Parameters.AddWithValue("$limit", limit) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            let results = ResizeArray<FailureRecord>()
            while reader.Read() do
                results.Add(readFailure reader)
            return List.ofSeq results
        }

        member _.GetFailureAsync(id, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <- "SELECT Id, ProjectId, Title, Description, Error, Attempt, CreatedAt, ResolvedByWorkflowId FROM failures WHERE Id = $id"
            cmd.Parameters.AddWithValue("$id", id) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            if reader.Read() then return Some (readFailure reader) else return None
        }

        member _.LinkFailureToWorkflowAsync(failureId, workflowId, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use tx = conn.BeginTransaction()
            let projectOf (table: string) = task {
                use cmd = conn.CreateCommand()
                cmd.Transaction <- tx
                cmd.CommandText <- sprintf "SELECT ProjectId FROM %s WHERE Id = $id" table
                cmd.Parameters.AddWithValue("$id", (if table = "failures" then box failureId else box workflowId)) |> ignore
                let! value = cmd.ExecuteScalarAsync(ct)
                if isNull value || value = box DBNull.Value then return None
                else return Some (Convert.ToString(value, Globalization.CultureInfo.InvariantCulture))
            }
            let! failureProject = projectOf "failures"
            let! workflowProject = projectOf "workflows"
            match failureProject, workflowProject with
            | Some fp, Some wp when fp = wp ->
                use cmd = conn.CreateCommand()
                cmd.Transaction <- tx
                cmd.CommandText <- "UPDATE failures SET ResolvedByWorkflowId = $workflow WHERE Id = $failure"
                cmd.Parameters.AddWithValue("$workflow", workflowId) |> ignore
                cmd.Parameters.AddWithValue("$failure", failureId) |> ignore
                let! affected = cmd.ExecuteNonQueryAsync(ct)
                do! tx.CommitAsync(ct)
                return affected > 0
            | _ ->
                tx.Rollback()
                return false
        }

        member _.DeleteWorkflowAsync(id, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use tx = conn.BeginTransaction()
            use unlink = conn.CreateCommand()
            unlink.Transaction <- tx
            unlink.CommandText <- "UPDATE failures SET ResolvedByWorkflowId = NULL WHERE ResolvedByWorkflowId = $id"
            unlink.Parameters.AddWithValue("$id", id) |> ignore
            let! _ = unlink.ExecuteNonQueryAsync(ct)
            use cmd = conn.CreateCommand()
            cmd.Transaction <- tx
            cmd.CommandText <- "DELETE FROM workflows WHERE Id = $id"
            cmd.Parameters.AddWithValue("$id", id) |> ignore
            let! affected = cmd.ExecuteNonQueryAsync(ct)
            do! tx.CommitAsync(ct)
            return affected > 0
        }

        member _.DeleteFailureAsync(id, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <- "DELETE FROM failures WHERE Id = $id"
            cmd.Parameters.AddWithValue("$id", id) |> ignore
            let! affected = cmd.ExecuteNonQueryAsync(ct)
            return affected > 0
        }

    // -------------------- IStatsStore --------------------

    interface IStatsStore with
        member this.GetProjectStatsAsync(projectId, since, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            let addParams (cmd: SqliteCommand) =
                match projectId with
                | Some p -> cmd.Parameters.AddWithValue("$project", p) |> ignore
                | None -> ()
                match since with
                | Some date -> cmd.Parameters.AddWithValue("$since", formatDate (date.ToUniversalTime())) |> ignore
                | None -> ()
            let whereWith (extra: string list) =
                let clauses = ResizeArray<string>()
                if projectId.IsSome then clauses.Add "ProjectId = $project"
                if since.IsSome then clauses.Add "CreatedAt >= $since"
                for clause in extra do clauses.Add clause
                if clauses.Count = 0 then "" else " WHERE " + String.concat " AND " clauses
            let count (sql: string) = task {
                use cmd = conn.CreateCommand()
                cmd.CommandText <- sql
                addParams cmd
                let! value = cmd.ExecuteScalarAsync(ct)
                return Convert.ToInt32(value, Globalization.CultureInfo.InvariantCulture)
            }
            let! memories = count ("SELECT COUNT(*) FROM memories" + whereWith [])
            let! indexEntries = count ("SELECT COUNT(*) FROM memories" + whereWith [ "Kind IN ('project-index', 'code-chunk', 'doc-chunk')" ])
            let! failures = count ("SELECT COUNT(*) FROM failures" + whereWith [])
            let! linkedFailures = count ("SELECT COUNT(*) FROM failures" + whereWith [ "ResolvedByWorkflowId IS NOT NULL" ])
            let! workflows = count ("SELECT COUNT(*) FROM workflows" + whereWith [])
            let! verifiedWorkflows = count ("SELECT COUNT(*) FROM workflows" + whereWith [ "Verified <> 0"; "Evidence <> ''" ])

            // All failures, also when a window is set: a failure in the window can repeat one from before it.
            let! failureRows = task {
                use cmd = conn.CreateCommand()
                cmd.CommandText <-
                    "SELECT Id, ProjectId, Title, Description, Error, Attempt, CreatedAt, ResolvedByWorkflowId, Embedding FROM failures"
                    + (if projectId.IsSome then " WHERE ProjectId = $project" else "")
                    + " ORDER BY CreatedAt ASC, Id ASC"
                addParams cmd
                use! reader = cmd.ExecuteReaderAsync(ct)
                let rows = ResizeArray<FailureRecord * float32 array>()
                while reader.Read() do
                    let failure = readFailure reader
                    let embedding = if reader.IsDBNull 8 then [||] else decodeEmbedding (reader.GetFieldValue<byte[]>(8))
                    rows.Add(failure, embedding)
                return List.ofSeq rows
            }
            let prepared = ResizeArray<FailureRecord * float32 array>()
            let updates = ResizeArray<int64 * float32 array>()
            for failure, embedding in failureRows do
                let! vector = task {
                    if embedding.Length > 0 && embedding.Length = embedder.Dimensions then
                        return embedding
                    else
                        return! this.EmbedOneAsync(failureEmbeddingText failure, ct)
                }
                if vector.Length > 0 && vector.Length <> embedding.Length then updates.Add(failure.Id, vector)
                prepared.Add(failure, vector)
            if updates.Count > 0 then
                do! persistEmbeddingsAsync conn "failures" (List.ofSeq updates) ct
            let items = prepared.ToArray()
            let mutable repeated = 0
            for i in 1 .. items.Length - 1 do
                let failure, vector = items.[i]
                let inWindow = since |> Option.forall (fun date -> failure.CreatedAt >= date)
                if inWindow && vector.Length > 0 then
                    let mutable isRepeat = false
                    let mutable j = 0
                    while not isRepeat && j < i do
                        let previous, previousVector = items.[j]
                        if previous.ProjectId = failure.ProjectId
                           && previousVector.Length = vector.Length
                           && Vectors.cosine vector previousVector >= 0.8 then
                            isRepeat <- true
                        j <- j + 1
                    if isRepeat then repeated <- repeated + 1
            return {
                ProjectId = projectId
                Since = since
                Memories = memories
                Notes = memories - indexEntries
                IndexEntries = indexEntries
                Failures = failures
                RepeatedFailures = repeated
                RepeatRate = if failures = 0 then 0.0 else float repeated / float failures
                LinkedFailures = linkedFailures
                Workflows = workflows
                VerifiedWorkflows = verifiedWorkflows
            }
        }

    // -------------------- IBackupStore --------------------

    interface IBackupStore with
        member _.BackupToAsync(destination, ct) = task {
            ct.ThrowIfCancellationRequested()
            ensureInitialized ()
            let sourceFull = Path.GetFullPath dbPath
            let destinationFull = Path.GetFullPath destination
            if String.Equals(sourceFull, destinationFull, StringComparison.Ordinal) then
                raise (InvalidOperationException("Backup destination must be different from the current database."))
            PrivateFiles.createDirectory (Path.GetDirectoryName destinationFull)
            PrivateFiles.prepareDatabase destinationFull
            use source = openConn ()
            let destinationConnectionString = SqliteConnectionStringBuilder(DataSource = destinationFull).ToString()
            use destinationConnection = new SqliteConnection(destinationConnectionString)
            destinationConnection.Open()
            source.BackupDatabase(destinationConnection)
            ct.ThrowIfCancellationRequested()
            return ()
        }

    // -------------------- IAuditLog --------------------

    interface IAuditLog with
        member _.WriteAsync(evt, ct) = task {
            ensureInitialized ()
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <-
                "INSERT INTO audit_events (Timestamp, Actor, Action, Resource, Outcome, Detail) VALUES ($timestamp, $actor, $action, $resource, $outcome, $detail)"
            cmd.Parameters.AddWithValue("$timestamp", formatDate (if evt.Timestamp = DateTimeOffset.MinValue then DateTimeOffset.UtcNow else evt.Timestamp)) |> ignore
            cmd.Parameters.AddWithValue("$actor", evt.Actor) |> ignore
            cmd.Parameters.AddWithValue("$action", evt.Action) |> ignore
            cmd.Parameters.AddWithValue("$resource", evt.Resource) |> ignore
            cmd.Parameters.AddWithValue("$outcome", evt.Outcome) |> ignore
            cmd.Parameters.AddWithValue("$detail", SecretRedaction.redact evt.Detail) |> ignore
            let! _ = cmd.ExecuteNonQueryAsync(ct)
            return ()
        }

        member _.ListAsync(limit, ct) = task {
            ensureInitialized ()
            let limit = if limit > 0 then limit else 100
            use conn = openConn ()
            use cmd = conn.CreateCommand()
            cmd.CommandText <- "SELECT Timestamp, Actor, Action, Resource, Outcome, Detail FROM audit_events ORDER BY Id DESC LIMIT $limit"
            cmd.Parameters.AddWithValue("$limit", limit) |> ignore
            use! reader = cmd.ExecuteReaderAsync(ct)
            let results = ResizeArray<AuditEvent>()
            while reader.Read() do
                results.Add(readAudit reader)
            return List.ofSeq results
        }

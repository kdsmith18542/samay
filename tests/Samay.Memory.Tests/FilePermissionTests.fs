module Samay.Memory.Tests.FilePermissionTests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Microsoft.Data.Sqlite
open Xunit
open Samay.Core
open Samay.Memory

let private ownerFile = UnixFileMode.UserRead ||| UnixFileMode.UserWrite
let private ownerFolder = ownerFile ||| UnixFileMode.UserExecute
let private readableByAll = ownerFile ||| UnixFileMode.GroupRead ||| UnixFileMode.OtherRead

let private newFolder () = Path.Combine(Path.GetTempPath(), "samay-private-" + Guid.NewGuid().ToString("N"))

/// On Windows only the mode checks are left out: the same code has to work there.
let private assertMode (expected: UnixFileMode) (path: string) =
    Assert.True(File.Exists path || Directory.Exists path, path)
    if not (OperatingSystem.IsWindows()) then Assert.Equal(expected, File.GetUnixFileMode path)

let private makeReadable (path: string) =
    if not (OperatingSystem.IsWindows()) then File.SetUnixFileMode(path, readableByAll)

let private openStore (db: string) =
    let store = SqliteMemoryStore(db, HashEmbedder() :> IEmbeddingClient)
    (store :> IMemoryStore).InitializeAsync(CancellationToken.None).GetAwaiter().GetResult()
    store

let private note: MemoryRecord =
    { Id = "n1"; ProjectId = "p"; Kind = "note"; Title = "Title"; Content = "Content"; Tags = []; Importance = 0.5; CreatedAt = DateTimeOffset.UtcNow }

/// An open connection keeps the write-ahead log and its index on disk.
let private connect (db: string) =
    let conn = new SqliteConnection(SqliteConnectionStringBuilder(DataSource = db).ToString())
    conn.Open()
    use cmd = conn.CreateCommand()
    cmd.CommandText <- "SELECT COUNT(*) FROM memories"
    cmd.ExecuteScalar() |> ignore
    conn

[<Fact>]
let ``a new database, its folder and the files beside it are for the current user only`` () : Task = task {
    let folder = newFolder ()
    let db = Path.Combine(folder, "samay.db")
    let store = openStore db
    use _conn = connect db
    let! _ = (store :> IMemoryStore).StoreAsync(note, CancellationToken.None)
    assertMode ownerFolder folder
    for suffix in [ ""; "-wal"; "-shm" ] do assertMode ownerFile (db + suffix)
}

[<Fact>]
let ``opening an existing database takes away other users' access and keeps its records`` () : Task = task {
    let folder = newFolder ()
    let db = Path.Combine(folder, "samay.db")
    let! _ = (openStore db :> IMemoryStore).StoreAsync(note, CancellationToken.None)
    use _conn = connect db
    for suffix in [ ""; "-wal"; "-shm" ] do makeReadable (db + suffix)
    let! stored = (openStore db :> IMemoryStore).GetAsync("n1", CancellationToken.None)
    Assert.Equal("Content", stored.Value.Content)
    for suffix in [ ""; "-wal"; "-shm" ] do assertMode ownerFile (db + suffix)
}

[<Fact>]
let ``an existing folder keeps its permissions`` () =
    let folder = newFolder ()
    Directory.CreateDirectory folder |> ignore
    let before = if OperatingSystem.IsWindows() then UnixFileMode.None else File.GetUnixFileMode folder
    openStore (Path.Combine(folder, "samay.db")) |> ignore
    assertMode before folder

[<Fact>]
let ``a backup is for the current user only, also when it replaces an older one`` () : Task = task {
    let folder = newFolder ()
    let store = openStore (Path.Combine(folder, "samay.db"))
    let! _ = (store :> IMemoryStore).StoreAsync(note, CancellationToken.None)
    let backup = Path.Combine(folder, "backups", "samay.db")
    do! (store :> IBackupStore).BackupToAsync(backup, CancellationToken.None)
    assertMode ownerFile backup
    makeReadable backup
    do! (store :> IBackupStore).BackupToAsync(backup, CancellationToken.None)
    assertMode ownerFile backup
    let! stored = (openStore backup :> IMemoryStore).GetAsync("n1", CancellationToken.None)
    Assert.True(stored.IsSome)
}

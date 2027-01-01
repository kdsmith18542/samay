namespace Samay.Core

open System
open System.IO

/// Files that only the current user can read, on Linux and macOS. On Windows, files keep the permissions they
/// inherit from their folder, so nothing is changed there.
module PrivateFiles =

    let private ownerOnly =
        UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute

    /// Create a folder, and the folders above it that are missing, for the current user only. Existing ones don't change.
    let createDirectory (path: string) : unit =
        if not (String.IsNullOrEmpty path) then
            if OperatingSystem.IsWindows() then Directory.CreateDirectory path |> ignore
            else Directory.CreateDirectory(path, ownerOnly) |> ignore

    /// Create a new file for writing that only the current user can read. Fails when the file exists.
    let create (path: string) : FileStream =
        let options = FileStreamOptions(Mode = FileMode.CreateNew, Access = FileAccess.Write)
        if not (OperatingSystem.IsWindows()) then
            options.UnixCreateMode <- UnixFileMode.UserRead ||| UnixFileMode.UserWrite
        new FileStream(path, options)

    /// Take away other users' access to an existing file. The file stays as it is when it is missing, when it
    /// belongs to another user, or when its file system has no permissions. The file isn't opened, because closing
    /// a database file would release SQLite's locks on it.
    let restrict (path: string) : unit =
        if not (OperatingSystem.IsWindows()) then
            try
                if File.Exists path then
                    let mode = File.GetUnixFileMode path
                    let restricted = mode &&& ownerOnly
                    if restricted <> mode then File.SetUnixFileMode(path, restricted)
            with
            | :? IOException | :? UnauthorizedAccessException -> ()

    /// Prepare a file that SQLite is about to open or create. SQLite gives the files beside a database the
    /// permissions of the database file, so those need attention only when they already exist.
    let prepareDatabase (path: string) : unit =
        if not (File.Exists path) then
            try (create path).Dispose()
            // Another process created it first, or SQLite reports what is wrong with the path.
            with :? IOException | :? UnauthorizedAccessException -> ()
        for suffix in [ ""; "-wal"; "-shm"; "-journal" ] do restrict (path + suffix)

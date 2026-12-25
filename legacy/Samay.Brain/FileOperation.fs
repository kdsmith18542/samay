namespace Samay.Brain

type FileOperation =
    | Create of string
    | Delete of string
    | Update of string * string
    | Move of string * string

/// File operation errors
and FileOperationError =
    | FileNotFound of string
    | PermissionDenied of string
    | IOError of string
    | UnknownError of string

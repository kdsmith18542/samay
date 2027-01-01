namespace Samay.Tools

open System
open System.IO
open System.Text
open System.Threading.Tasks

/// Reads what a shell command prints. On Windows, some programs print UTF-8 and others use the console's code page,
/// also within one command.
module private CommandOutput =

    let private strictUtf8 = UTF8Encoding(false, true)

    /// Read each line as UTF-8, or in the other encoding when it isn't valid UTF-8.
    let decode (other: Encoding) (bytes: byte[]) : string =
        let text = StringBuilder()
        let mutable start = 0
        while start < bytes.Length do
            let count =
                match Array.IndexOf(bytes, 10uy, start) with
                | -1 -> bytes.Length - start
                | lineEnd -> lineEnd - start + 1
            let line =
                try strictUtf8.GetString(bytes, start, count)
                with :? DecoderFallbackException -> other.GetString(bytes, start, count)
            text.Append line |> ignore
            start <- start + count
        text.ToString()

    /// Read a redirected stream to its end. Its own encoding is the console's.
    let readAsync (reader: StreamReader) : Task<string> = task {
        use buffer = new MemoryStream()
        do! reader.BaseStream.CopyToAsync buffer
        let bytes = buffer.ToArray()
        let startsWith (mark: byte list) = bytes.AsSpan().StartsWith(ReadOnlySpan(Array.ofList mark))
        if startsWith [ 0xFFuy; 0xFEuy ] || startsWith [ 0xFEuy; 0xFFuy ] then
            // The output says that it is UTF-16.
            use marked = new StreamReader(new MemoryStream(bytes), Encoding.Unicode, true)
            return marked.ReadToEnd()
        else return (decode reader.CurrentEncoding bytes).TrimStart '\uFEFF'
    }

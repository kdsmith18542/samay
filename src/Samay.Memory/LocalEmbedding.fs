namespace Samay.Memory

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open System.Reflection
open System.Text
open System.Threading.Tasks
open Samay.Core

/// Tokenizer and static token vectors for the bundled offline neural embedding model.
module private LocalModel =

    type Model = {
        Vocab: Dictionary<string, int>
        Vectors: float32 array
        Dim: int
        UnknownId: int option
    }

    let private resourceName = "Samay.Memory.local-embedding.bin"

    let private load () : Model =
        use stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
        if isNull stream then failwithf "Missing embedded local embedding model: %s" resourceName
        use reader = new BinaryReader(stream, Encoding.UTF8, false)
        let magic = Encoding.ASCII.GetString(reader.ReadBytes(8))
        if magic <> "SAMAYEMB" then failwith "Invalid local embedding model file"
        let version = reader.ReadUInt32()
        if version <> 1u then failwithf "Unsupported local embedding model version: %d" version
        let rows = int (reader.ReadUInt32())
        let dim = int (reader.ReadUInt32())
        let vocab = Dictionary<string, int>(rows, StringComparer.Ordinal)
        for i in 0 .. rows - 1 do
            let length = int (reader.ReadUInt16())
            let token = Encoding.UTF8.GetString(reader.ReadBytes(length))
            vocab.[token] <- i
        let scales = Array.zeroCreate<float32> rows
        for i in 0 .. rows - 1 do
            scales.[i] <- reader.ReadSingle()
        let quantized = reader.ReadBytes(rows * dim)
        if quantized.Length <> rows * dim then failwith "Truncated local embedding model file"
        let vectors = Array.zeroCreate<float32> (rows * dim)
        for row in 0 .. rows - 1 do
            let scale = scales.[row]
            let offset = row * dim
            for column in 0 .. dim - 1 do
                vectors.[offset + column] <- float32 (sbyte quantized.[offset + column]) * scale
        let unknownId =
            match vocab.TryGetValue("[UNK]") with
            | true, id -> Some id
            | _ -> None
        { Vocab = vocab; Vectors = vectors; Dim = dim; UnknownId = unknownId }

    let private model = lazy (load ())

    let private isControl (ch: char) =
        let code = int ch
        if code = 0x09 || code = 0x0A || code = 0x0D then false
        else Char.IsControl ch

    let private isWhitespace (ch: char) =
        ch = ' ' || ch = '\t' || ch = '\n' || ch = '\r' || Char.GetUnicodeCategory ch = UnicodeCategory.SpaceSeparator

    let private isPunctuation (ch: char) =
        let code = int ch
        if (code >= 33 && code <= 47) || (code >= 58 && code <= 64) || (code >= 91 && code <= 96) || (code >= 123 && code <= 126) then true
        else
            match Char.GetUnicodeCategory ch with
            | UnicodeCategory.ConnectorPunctuation
            | UnicodeCategory.DashPunctuation
            | UnicodeCategory.OpenPunctuation
            | UnicodeCategory.ClosePunctuation
            | UnicodeCategory.InitialQuotePunctuation
            | UnicodeCategory.FinalQuotePunctuation
            | UnicodeCategory.OtherPunctuation -> true
            | _ -> false

    let private isChinese (ch: char) =
        let code = int ch
        (code >= 0x4E00 && code <= 0x9FFF)
        || (code >= 0x3400 && code <= 0x4DBF)
        || (code >= 0xF900 && code <= 0xFAFF)

    /// Strip accents without String.Normalize, which is unavailable in invariant globalization mode.
    let private foldLatin (ch: char) =
        match ch with
        | 'à' | 'á' | 'â' | 'ã' | 'ä' | 'å' | 'ā' | 'ă' | 'ą' -> 'a'
        | 'ç' | 'ć' | 'ĉ' | 'ċ' | 'č' -> 'c'
        | 'ď' | 'đ' -> 'd'
        | 'è' | 'é' | 'ê' | 'ë' | 'ē' | 'ĕ' | 'ė' | 'ę' | 'ě' -> 'e'
        | 'ĝ' | 'ğ' | 'ġ' | 'ģ' -> 'g'
        | 'ĥ' | 'ħ' -> 'h'
        | 'ì' | 'í' | 'î' | 'ï' | 'ĩ' | 'ī' | 'ĭ' | 'į' | 'ı' -> 'i'
        | 'ĵ' -> 'j'
        | 'ķ' -> 'k'
        | 'ĺ' | 'ļ' | 'ľ' | 'ŀ' | 'ł' -> 'l'
        | 'ñ' | 'ń' | 'ņ' | 'ň' | 'ŉ' -> 'n'
        | 'ò' | 'ó' | 'ô' | 'õ' | 'ö' | 'ø' | 'ō' | 'ŏ' | 'ő' -> 'o'
        | 'ŕ' | 'ŗ' | 'ř' -> 'r'
        | 'ś' | 'ŝ' | 'ş' | 'š' -> 's'
        | 'ţ' | 'ť' | 'ŧ' -> 't'
        | 'ù' | 'ú' | 'û' | 'ü' | 'ũ' | 'ū' | 'ŭ' | 'ů' | 'ű' | 'ų' -> 'u'
        | 'ŵ' -> 'w'
        | 'ý' | 'ÿ' | 'ŷ' -> 'y'
        | 'ź' | 'ż' | 'ž' -> 'z'
        | other -> other

    let private normalize (text: string) =
        let sb = StringBuilder(text.Length)
        for ch in text do
            let code = int ch
            if code = 0 || code = 0xFFFD || isControl ch then ()
            elif isWhitespace ch then sb.Append(' ') |> ignore
            elif isChinese ch then sb.Append(' ').Append(ch).Append(' ') |> ignore
            else sb.Append(foldLatin (Char.ToLowerInvariant ch)) |> ignore
        sb.ToString()

    let private wordPiece (vocab: Dictionary<string, int>) (word: string) : int list =
        if word.Length > 100 then []
        else
            let pieces = ResizeArray<int>()
            let mutable start = 0
            let mutable ok = true
            while ok && start < word.Length do
                let mutable finish = word.Length
                let mutable found = -1
                while finish > start && found < 0 do
                    let piece =
                        if start = 0 then word.Substring(start, finish - start)
                        else "##" + word.Substring(start, finish - start)
                    match vocab.TryGetValue piece with
                    | true, id -> found <- id
                    | _ -> finish <- finish - 1
                if found < 0 then ok <- false
                else
                    pieces.Add found
                    start <- finish
            if ok then List.ofSeq pieces else []

    let private tokenize (m: Model) (text: string) : int list =
        let normalized = normalize text
        let ids = ResizeArray<int>()
        let word = StringBuilder()
        let emit (pieces: int list) =
            for id in pieces do
                if Some id <> m.UnknownId then ids.Add id
        let emitWord () =
            if word.Length > 0 then
                emit (wordPiece m.Vocab (word.ToString()))
                word.Clear() |> ignore
        for ch in normalized do
            if isWhitespace ch then emitWord ()
            elif isPunctuation ch then
                emitWord ()
                emit (wordPiece m.Vocab (string ch))
            else word.Append(ch) |> ignore
        emitWord ()
        List.ofSeq ids

    let dimensions () = model.Value.Dim

    let embed (text: string) : float32 array =
        let m = model.Value
        let ids = tokenize m text
        let vector = Array.zeroCreate<float32> m.Dim
        if not (List.isEmpty ids) then
            for id in ids do
                let offset = id * m.Dim
                for column in 0 .. m.Dim - 1 do
                    vector.[column] <- vector.[column] + m.Vectors.[offset + column]
            let inv = 1.0f / float32 ids.Length
            for column in 0 .. m.Dim - 1 do
                vector.[column] <- vector.[column] * inv
            let mutable norm = 0.0f
            for value in vector do
                norm <- norm + value * value
            if norm > 1e-24f then
                let n = sqrt norm
                for column in 0 .. m.Dim - 1 do
                    vector.[column] <- vector.[column] / n
        vector

/// Offline neural embedding client using the bundled static embeddings.
/// It runs on the CPU with no server, GPU, network or native library.
type LocalEmbeddingClient() =
    interface IEmbeddingClient with
        member _.Dimensions = LocalModel.dimensions ()
        member _.EmbedAsync(texts, _ct) =
            Task.FromResult(texts |> List.map LocalModel.embed)

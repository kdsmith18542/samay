namespace Samay.Brain

type ScanResult = {
    Id: string
    FilePath: string
    Status: string
    IssuesFound: int
    Timestamp: System.DateTimeOffset
    Metadata: Map<string, obj>
}

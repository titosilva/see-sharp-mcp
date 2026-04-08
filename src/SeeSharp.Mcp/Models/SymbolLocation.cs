namespace SeeSharp.Mcp.Models;

public record SymbolLocation(
    string FilePath,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string? Snippet,
    string SymbolName,
    string SymbolKind,
    bool IsGenerated = false);

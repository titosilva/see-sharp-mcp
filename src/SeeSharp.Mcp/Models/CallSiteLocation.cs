namespace SeeSharp.Mcp.Models;

public record CallSiteLocation(
    string FilePath,
    int Line,
    int Column,
    string? Snippet,
    string ContainingMember)
    : SymbolLocation(FilePath, Line, Column, Line, Column, Snippet, ContainingMember, "CallSite");

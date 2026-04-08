namespace SeeSharp.Mcp.Models;

public record DiagnosticEntry(
    string Id,
    string Severity,
    string Message,
    string FilePath,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string? HelpLink);

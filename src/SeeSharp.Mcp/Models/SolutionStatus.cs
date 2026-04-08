namespace SeeSharp.Mcp.Models;

public record SolutionStatus(
    string SolutionPath,
    bool IsReady,
    int ProjectCount,
    int DocumentCount,
    int ErrorCount,
    int WarningCount,
    List<string> Warnings,
    DateTime LoadedAt,
    DateTime LastAccessedAt);

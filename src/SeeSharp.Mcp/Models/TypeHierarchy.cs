namespace SeeSharp.Mcp.Models;

public record TypeHierarchy(
    SymbolInfo Self,
    List<SymbolInfo> BaseChain,
    List<SymbolInfo> Interfaces,
    List<SymbolInfo> DirectSubtypes,
    List<SymbolInfo> AllSubtypes,
    bool Truncated = false,
    int? TruncatedAt = null);

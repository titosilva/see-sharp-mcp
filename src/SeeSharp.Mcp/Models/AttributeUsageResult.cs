namespace SeeSharp.Mcp.Models;

public record AttributeUsageResult(
    string SymbolName,
    string SymbolKind,
    string ContainingType,
    SymbolLocation DeclarationLocation,
    List<string> AttributeArguments);

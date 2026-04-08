namespace SeeSharp.Mcp.Models;

public record SymbolInfo(
    string Name,
    string FullName,
    string Kind,
    string Accessibility,
    bool IsStatic,
    string? ContainingType,
    string? ContainingNamespace,
    string DeclaringAssembly,
    List<string> Attributes,
    string? DocumentationComment,
    SymbolLocation? DeclarationLocation);

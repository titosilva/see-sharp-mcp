namespace SeeSharp.Mcp.Models;

public record TypeMember(
    string Name,
    string Kind,
    string Signature,
    string Accessibility,
    bool IsStatic,
    bool IsAbstract,
    bool IsOverride,
    SymbolLocation? DeclarationLocation);

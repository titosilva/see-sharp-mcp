namespace SeeSharp.Mcp.Models;

public record TypeDependencies(
    SymbolInfo Type,
    List<SymbolInfo> FieldTypes,
    List<SymbolInfo> MethodParameterTypes,
    List<SymbolInfo> MethodReturnTypes,
    List<SymbolInfo> BaseTypes,
    List<SymbolInfo> ImplementedInterfaces,
    int TotalUniqueCount);

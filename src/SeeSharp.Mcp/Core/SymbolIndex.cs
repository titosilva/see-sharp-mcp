using Microsoft.CodeAnalysis;

namespace SeeSharp.Mcp.Core;

public sealed class SymbolIndex
{
    private readonly Dictionary<string, List<INamedTypeSymbol>> _typesBySimpleName;
    private readonly Dictionary<string, INamedTypeSymbol> _typesByFullName;
    private readonly Dictionary<string, List<INamedTypeSymbol>> _implementors;    // key: interface full name
    private readonly Dictionary<string, List<INamedTypeSymbol>> _derivedTypes;   // key: base class full name
    private readonly Dictionary<string, List<INamedTypeSymbol>> _typesByAttribute; // key: attribute full name (short + long)
    private readonly Dictionary<string, Compilation> _symbolToCompilation;        // key: symbol.ToDisplayString()

    private SymbolIndex(
        Dictionary<string, List<INamedTypeSymbol>> typesBySimpleName,
        Dictionary<string, INamedTypeSymbol> typesByFullName,
        Dictionary<string, List<INamedTypeSymbol>> implementors,
        Dictionary<string, List<INamedTypeSymbol>> derivedTypes,
        Dictionary<string, List<INamedTypeSymbol>> typesByAttribute,
        Dictionary<string, Compilation> symbolToCompilation)
    {
        _typesBySimpleName = typesBySimpleName;
        _typesByFullName = typesByFullName;
        _implementors = implementors;
        _derivedTypes = derivedTypes;
        _typesByAttribute = typesByAttribute;
        _symbolToCompilation = symbolToCompilation;
    }

    public static async Task<SymbolIndex> BuildAsync(
        IReadOnlyDictionary<ProjectId, Compilation> compilations,
        CancellationToken ct)
    {
        return await Task.Run(() => Build(compilations, ct), ct).ConfigureAwait(false);
    }

    private static SymbolIndex Build(
        IReadOnlyDictionary<ProjectId, Compilation> compilations,
        CancellationToken ct)
    {
        var typesBySimpleName = new Dictionary<string, List<INamedTypeSymbol>>(StringComparer.Ordinal);
        var typesByFullName = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        var implementors = new Dictionary<string, List<INamedTypeSymbol>>(StringComparer.Ordinal);
        var derivedTypes = new Dictionary<string, List<INamedTypeSymbol>>(StringComparer.Ordinal);
        var typesByAttribute = new Dictionary<string, List<INamedTypeSymbol>>(StringComparer.Ordinal);
        var symbolToCompilation = new Dictionary<string, Compilation>(StringComparer.Ordinal);

        foreach (var compilation in compilations.Values)
        {
            ct.ThrowIfCancellationRequested();
            CollectTypes(compilation.GlobalNamespace, compilation,
                typesBySimpleName, typesByFullName, implementors, derivedTypes,
                typesByAttribute, symbolToCompilation);
        }

        return new SymbolIndex(typesBySimpleName, typesByFullName, implementors,
            derivedTypes, typesByAttribute, symbolToCompilation);
    }

    private static void CollectTypes(
        INamespaceSymbol ns,
        Compilation compilation,
        Dictionary<string, List<INamedTypeSymbol>> typesBySimpleName,
        Dictionary<string, INamedTypeSymbol> typesByFullName,
        Dictionary<string, List<INamedTypeSymbol>> implementors,
        Dictionary<string, List<INamedTypeSymbol>> derivedTypes,
        Dictionary<string, List<INamedTypeSymbol>> typesByAttribute,
        Dictionary<string, Compilation> symbolToCompilation)
    {
        foreach (var type in ns.GetTypeMembers())
            CollectType(type, compilation, typesBySimpleName, typesByFullName,
                implementors, derivedTypes, typesByAttribute, symbolToCompilation);

        foreach (var nested in ns.GetNamespaceMembers())
            CollectTypes(nested, compilation, typesBySimpleName, typesByFullName,
                implementors, derivedTypes, typesByAttribute, symbolToCompilation);
    }

    private static void CollectType(
        INamedTypeSymbol type,
        Compilation compilation,
        Dictionary<string, List<INamedTypeSymbol>> typesBySimpleName,
        Dictionary<string, INamedTypeSymbol> typesByFullName,
        Dictionary<string, List<INamedTypeSymbol>> implementors,
        Dictionary<string, List<INamedTypeSymbol>> derivedTypes,
        Dictionary<string, List<INamedTypeSymbol>> typesByAttribute,
        Dictionary<string, Compilation> symbolToCompilation)
    {
        var simpleName = type.Name;
        var fullName = type.ToDisplayString();

        // Deduplicate across compilations: the same type can appear in multiple
        // compilations (e.g., Core types appear in both Core and App compilations).
        if (!typesByFullName.TryAdd(fullName, type))
        {
            // Already indexed from another compilation — skip to avoid duplicates.
            // Still recurse into nested types in case they differ.
            foreach (var nested in type.GetTypeMembers())
                CollectType(nested, compilation, typesBySimpleName, typesByFullName,
                    implementors, derivedTypes, typesByAttribute, symbolToCompilation);
            return;
        }

        if (!typesBySimpleName.TryGetValue(simpleName, out var simpleList))
        {
            simpleList = new List<INamedTypeSymbol>();
            typesBySimpleName[simpleName] = simpleList;
        }
        simpleList.Add(type);

        symbolToCompilation.TryAdd(fullName, compilation);

        // Base class (derived types index)
        if (type.BaseType != null && type.BaseType.SpecialType != SpecialType.System_Object)
        {
            var baseFullName = type.BaseType.ToDisplayString();
            if (!derivedTypes.TryGetValue(baseFullName, out var derivedList))
            {
                derivedList = new List<INamedTypeSymbol>();
                derivedTypes[baseFullName] = derivedList;
            }
            derivedList.Add(type);
        }

        // Interfaces (implementors index)
        foreach (var iface in type.Interfaces)
        {
            var ifaceFullName = iface.ToDisplayString();
            if (!implementors.TryGetValue(ifaceFullName, out var implList))
            {
                implList = new List<INamedTypeSymbol>();
                implementors[ifaceFullName] = implList;
            }
            implList.Add(type);
        }

        // Attributes index
        foreach (var attr in type.GetAttributes())
        {
            if (attr.AttributeClass is null) continue;
            var attrFullName = attr.AttributeClass.ToDisplayString();
            var attrSimpleName = attr.AttributeClass.Name;

            AddToAttributeIndex(typesByAttribute, attrFullName, type);
            // Also index by name without "Attribute" suffix for easy lookup
            if (attrSimpleName.EndsWith("Attribute", StringComparison.Ordinal))
                AddToAttributeIndex(typesByAttribute, attrSimpleName[..^"Attribute".Length], type);
            AddToAttributeIndex(typesByAttribute, attrSimpleName, type);
        }

        // Recurse into nested types
        foreach (var nested in type.GetTypeMembers())
            CollectType(nested, compilation, typesBySimpleName, typesByFullName,
                implementors, derivedTypes, typesByAttribute, symbolToCompilation);
    }

    private static void AddToAttributeIndex(
        Dictionary<string, List<INamedTypeSymbol>> index, string key, INamedTypeSymbol type)
    {
        if (!index.TryGetValue(key, out var list))
        {
            list = new List<INamedTypeSymbol>();
            index[key] = list;
        }
        list.Add(type);
    }

    public IReadOnlyList<INamedTypeSymbol> FindTypesByName(string name)
    {
        // Try full name first, then simple name
        if (_typesByFullName.TryGetValue(name, out var exact))
            return new[] { exact };
        if (_typesBySimpleName.TryGetValue(name, out var bySimple))
            return bySimple;
        return Array.Empty<INamedTypeSymbol>();
    }

    public IReadOnlyList<ISymbol> FindMembersByName(INamedTypeSymbol type, string memberName)
    {
        return type.GetMembers(memberName);
    }

    public IReadOnlyList<INamedTypeSymbol> GetDirectImplementors(INamedTypeSymbol interfaceSymbol)
    {
        var key = interfaceSymbol.ToDisplayString();
        return _implementors.TryGetValue(key, out var list) ? list : Array.Empty<INamedTypeSymbol>();
    }

    public IReadOnlyList<INamedTypeSymbol> GetDirectDerivedTypes(INamedTypeSymbol baseType)
    {
        var key = baseType.ToDisplayString();
        return _derivedTypes.TryGetValue(key, out var list) ? list : Array.Empty<INamedTypeSymbol>();
    }

    public IReadOnlyList<INamedTypeSymbol> GetTypesWithAttribute(string attributeTypeName)
    {
        // Try exact, then without Attribute suffix, then with suffix
        if (_typesByAttribute.TryGetValue(attributeTypeName, out var list))
            return list;
        var withSuffix = attributeTypeName.EndsWith("Attribute", StringComparison.Ordinal)
            ? attributeTypeName
            : attributeTypeName + "Attribute";
        if (_typesByAttribute.TryGetValue(withSuffix, out list))
            return list;
        return Array.Empty<INamedTypeSymbol>();
    }

    public Compilation? GetCompilationForSymbol(ISymbol symbol)
    {
        var key = symbol.ToDisplayString();
        return _symbolToCompilation.TryGetValue(key, out var comp) ? comp : null;
    }

    public IReadOnlyDictionary<string, List<INamedTypeSymbol>> TypesBySimpleName => _typesBySimpleName;
    public IReadOnlyDictionary<string, INamedTypeSymbol> TypesByFullName => _typesByFullName;
}

using System.ComponentModel;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using SeeSharp.Mcp.Core;
using SeeSharp.Mcp.Models;
using SymbolInfo = SeeSharp.Mcp.Models.SymbolInfo;

namespace SeeSharp.Mcp.Tools;

[McpServerToolType]
public static class TypeAnalysisTools
{
    [McpServerTool(Name = "get_type_hierarchy")]
    [Description("Get the full type hierarchy for a named type: its base class chain, all implemented interfaces, and all known direct and indirect subtypes within the solution.")]
    public static async Task<string> GetTypeHierarchy(
        SolutionRegistry registry,
        [Description("Simple or fully-qualified type name.")] string typeName,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var matches = handle.Index.FindTypesByName(typeName);
            if (matches.Count == 0)
                return JsonSerializer.Serialize(new { message = $"No types found matching '{typeName}'." });

            if (matches.Count > 1)
                return JsonSerializer.Serialize(new
                {
                    ambiguous = true,
                    message = "Multiple types match. Qualify the name.",
                    candidates = matches.Select(ToolHelpers.ToSymbolInfo).ToList()
                });

            var type = matches[0];

            // Base chain
            var baseChain = new List<SymbolInfo>();
            var current = type.BaseType;
            while (current is not null && current.SpecialType != SpecialType.System_Object)
            {
                baseChain.Add(ToolHelpers.ToSymbolInfo(current));
                current = current.BaseType;
            }
            if (current is not null && current.SpecialType == SpecialType.System_Object)
                baseChain.Add(ToolHelpers.ToSymbolInfo(current));

            var interfaces = type.Interfaces.Select(ToolHelpers.ToSymbolInfo).ToList();

            // Direct subtypes
            var directSubs = handle.Index.GetDirectDerivedTypes(type)
                .Concat(handle.Index.GetDirectImplementors(type))
                .Distinct(SymbolEqualityComparer.Default)
                .Cast<INamedTypeSymbol>()
                .Select(ToolHelpers.ToSymbolInfo)
                .ToList();

            // All subtypes (BFS)
            var cap = int.TryParse(Environment.GetEnvironmentVariable("ROSLYN_NAV_SUBTYPE_CAP"), out var c) ? c : 50;
            var allSubs = new List<SymbolInfo>();
            var visited = new HashSet<string>(StringComparer.Ordinal) { type.ToDisplayString() };
            var queue = new Queue<INamedTypeSymbol>(
                handle.Index.GetDirectDerivedTypes(type)
                    .Concat(handle.Index.GetDirectImplementors(type))
                    .Distinct(SymbolEqualityComparer.Default)
                    .Cast<INamedTypeSymbol>());

            while (queue.Count > 0 && allSubs.Count < cap)
            {
                var sub = queue.Dequeue();
                var subKey = sub.ToDisplayString();
                if (!visited.Add(subKey)) continue;
                allSubs.Add(ToolHelpers.ToSymbolInfo(sub));
                foreach (var child in handle.Index.GetDirectDerivedTypes(sub)
                    .Concat(handle.Index.GetDirectImplementors(sub))
                    .Distinct(SymbolEqualityComparer.Default)
                    .Cast<INamedTypeSymbol>())
                {
                    if (!visited.Contains(child.ToDisplayString()))
                        queue.Enqueue(child);
                }
            }

            var truncated = queue.Count > 0;
            var hierarchy = new TypeHierarchy(
                Self: ToolHelpers.ToSymbolInfo(type),
                BaseChain: baseChain,
                Interfaces: interfaces,
                DirectSubtypes: directSubs,
                AllSubtypes: allSubs,
                Truncated: truncated,
                TruncatedAt: truncated ? cap : null);

            return JsonSerializer.Serialize(hierarchy);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "get_type_members")]
    [Description("List all members of a type: methods, constructors, properties, fields, events, and nested types. Returns signature, accessibility, and declaration location for each member.")]
    public static async Task<string> GetTypeMembers(
        SolutionRegistry registry,
        [Description("Simple or fully-qualified type name.")] string typeName,
        [Description("If true, also include inherited (non-Object) members. Default: false.")] bool? includeInherited,
        [Description("Filter: 'public', 'protected', 'private', 'internal'. If omitted, returns all.")] string? accessibility,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var matches = handle.Index.FindTypesByName(typeName);
            if (matches.Count == 0)
                return JsonSerializer.Serialize(new { message = $"No types found matching '{typeName}'." });

            var type = matches[0];
            var members = type.GetMembers().ToList();
            var declaredNames = members.Select(m => m.Name + m.ToDisplayString()).ToHashSet(StringComparer.Ordinal);

            if (includeInherited == true)
            {
                var bt = type.BaseType;
                while (bt is not null && bt.SpecialType != SpecialType.System_Object)
                {
                    foreach (var m in bt.GetMembers())
                    {
                        var sig = m.Name + m.ToDisplayString();
                        if (declaredNames.Add(sig))
                            members.Add(m);
                    }
                    bt = bt.BaseType;
                }
            }

            var accFilter = accessibility?.ToLowerInvariant();
            var results = members
                .Where(m =>
                {
                    if (m.Name.StartsWith('<')) return false; // compiler-generated
                    if (accFilter is null) return true;
                    return m.DeclaredAccessibility.ToString().ToLowerInvariant() == accFilter;
                })
                .Select(m =>
                {
                    var kind = m switch
                    {
                        IMethodSymbol ms when ms.MethodKind == MethodKind.Constructor => "Constructor",
                        IMethodSymbol => "Method",
                        IPropertySymbol => "Property",
                        IFieldSymbol => "Field",
                        IEventSymbol => "Event",
                        INamedTypeSymbol => "NestedType",
                        _ => m.Kind.ToString()
                    };
                    var loc = m.Locations.FirstOrDefault(l => l.IsInSource);
                    return new TypeMember(
                        Name: m.Name,
                        Kind: kind,
                        Signature: m.ToDisplayString(),
                        Accessibility: m.DeclaredAccessibility.ToString(),
                        IsStatic: m.IsStatic,
                        IsAbstract: m.IsAbstract,
                        IsOverride: m is IMethodSymbol ms2 && ms2.IsOverride
                            || m is IPropertySymbol ps && ps.IsOverride,
                        DeclarationLocation: loc is null ? null : ToolHelpers.ToLocation(loc, m.Name, kind));
                })
                .OrderBy(m => m.Kind == "Constructor" ? 0 : 1)
                .ThenBy(m => m.Kind)
                .ThenBy(m => m.Name)
                .ToList();

            return JsonSerializer.Serialize(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "get_symbol_info")]
    [Description("Get detailed semantic information about any named symbol: type, accessibility, declaring assembly, all attributes, documentation comment, and declaration location.")]
    public static async Task<string> GetSymbolInfo(
        SolutionRegistry registry,
        [Description("Fully or partially qualified symbol name.")] string symbolName,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            // Try index first
            var types = handle.Index.FindTypesByName(symbolName);
            if (types.Count > 0)
            {
                var info = ToolHelpers.ToSymbolInfo(types[0]);
                if (types.Count > 1)
                {
                    var alts = string.Join(", ", types.Skip(1).Select(t => t.ToDisplayString()));
                    info = info with { DocumentationComment = $"[Disambiguation: also matches {alts}] {info.DocumentationComment}" };
                }
                return JsonSerializer.Serialize(info);
            }

            // Fallback to SymbolFinder across all projects
            var found = await SymbolFinder.FindSourceDeclarationsAsync(
                handle.Solution, symbolName, ignoreCase: false, cancellationToken).ConfigureAwait(false);
            var symbol = found.FirstOrDefault();
            if (symbol is null)
                return JsonSerializer.Serialize(new { message = $"No symbols found matching '{symbolName}'." });

            return JsonSerializer.Serialize(ToolHelpers.ToSymbolInfo(symbol));
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "find_attribute_usages")]
    [Description("Find all symbols (types, methods, properties, parameters) in the solution that are decorated with a specific attribute.")]
    public static async Task<string> FindAttributeUsages(
        SolutionRegistry registry,
        [Description("Short or fully-qualified attribute name (e.g. Authorize, System.ObsoleteAttribute).")] string attributeName,
        [Description("Restrict to: 'type', 'method', 'property', 'field', 'parameter'. If omitted, all.")] string? targetKind,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var results = new List<AttributeUsageResult>();
            var kindFilter = targetKind?.ToLowerInvariant();

            // Normalize attribute name for matching
            var attrShortName = attributeName.EndsWith("Attribute", StringComparison.Ordinal)
                ? attributeName[..^"Attribute".Length]
                : attributeName;
            var attrLongName = attributeName.EndsWith("Attribute", StringComparison.Ordinal)
                ? attributeName
                : attributeName + "Attribute";

            bool MatchesAttr(string? attrClassName) =>
                attrClassName is not null &&
                (attrClassName.Equals(attributeName, StringComparison.Ordinal)
                 || attrClassName.EndsWith("." + attrLongName, StringComparison.Ordinal)
                 || attrClassName.Equals(attrLongName, StringComparison.Ordinal)
                 || attrClassName.Equals(attrShortName, StringComparison.Ordinal)
                 || attrClassName.EndsWith("." + attrShortName, StringComparison.Ordinal));

            // Type-level
            if (kindFilter is null or "type")
            {
                var typesWithAttr = handle.Index.GetTypesWithAttribute(attributeName);
                foreach (var type in typesWithAttr)
                {
                    foreach (var attr in type.GetAttributes().Where(a => MatchesAttr(a.AttributeClass?.Name) || MatchesAttr(a.AttributeClass?.ToDisplayString())))
                    {
                        var loc = ToolHelpers.FirstSourceLocation(type);
                        if (loc is null) continue;
                        results.Add(new AttributeUsageResult(
                            SymbolName: type.ToDisplayString(),
                            SymbolKind: "Type",
                            ContainingType: type.ContainingType?.ToDisplayString() ?? type.ContainingNamespace?.ToDisplayString() ?? "",
                            DeclarationLocation: loc,
                            AttributeArguments: attr.ConstructorArguments.Select(a => a.ToString() ?? "").ToList()));
                    }
                }
            }

            // Member-level
            foreach (var type in handle.Index.TypesByFullName.Values)
            {
                foreach (var member in type.GetMembers())
                {
                    if (member.Name.StartsWith('<')) continue;
                    var memberKindStr = member switch
                    {
                        IMethodSymbol => "method",
                        IPropertySymbol => "property",
                        IFieldSymbol => "field",
                        _ => "other"
                    };
                    if (kindFilter is not null && kindFilter != memberKindStr) continue;
                    if (kindFilter is "type") continue;

                    foreach (var attr in member.GetAttributes().Where(a => MatchesAttr(a.AttributeClass?.Name) || MatchesAttr(a.AttributeClass?.ToDisplayString())))
                    {
                        var loc = ToolHelpers.FirstSourceLocation(member);
                        if (loc is null) continue;
                        results.Add(new AttributeUsageResult(
                            SymbolName: member.ToDisplayString(),
                            SymbolKind: memberKindStr,
                            ContainingType: type.ToDisplayString(),
                            DeclarationLocation: loc,
                            AttributeArguments: attr.ConstructorArguments.Select(a => a.ToString() ?? "").ToList()));
                    }
                }
            }

            return JsonSerializer.Serialize(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "get_type_dependencies")]
    [Description("Analyze what other types a given type directly depends on: field types, method parameter types, return types, base classes, and implemented interfaces. Useful for understanding coupling before refactoring.")]
    public static async Task<string> GetTypeDependencies(
        SolutionRegistry registry,
        [Description("Simple or fully-qualified type name.")] string typeName,
        [Description("If true, exclude System.* and Microsoft.* types. Default: true.")] bool? excludeSystemTypes,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var matches = handle.Index.FindTypesByName(typeName);
            if (matches.Count == 0)
                return JsonSerializer.Serialize(new { message = $"No types found matching '{typeName}'." });

            var type = matches[0];
            var exclude = excludeSystemTypes ?? true;

            var fieldTypes = new List<ITypeSymbol>();
            var paramTypes = new List<ITypeSymbol>();
            var returnTypes = new List<ITypeSymbol>();

            foreach (var member in type.GetMembers())
            {
                switch (member)
                {
                    case IFieldSymbol field:
                        fieldTypes.Add(field.Type);
                        break;
                    case IPropertySymbol prop:
                        fieldTypes.Add(prop.Type);
                        break;
                    case IMethodSymbol method when method.MethodKind != MethodKind.Constructor:
                        returnTypes.Add(method.ReturnType);
                        foreach (var p in method.Parameters)
                            paramTypes.Add(p.Type);
                        break;
                }
            }

            var allUnique = fieldTypes.Concat(paramTypes).Concat(returnTypes)
                .OfType<INamedTypeSymbol>()
                .Where(t => t.SpecialType == SpecialType.None)
                .Select(t => t.ToDisplayString())
                .Distinct(StringComparer.Ordinal)
                .Count();

            bool ShouldExclude(ITypeSymbol t)
            {
                if (!exclude) return false;
                var ns = t.ContainingNamespace?.ToDisplayString() ?? "";
                return ns.StartsWith("System", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft", StringComparison.Ordinal);
            }

            SymbolInfo? ToInfo(ITypeSymbol t) =>
                t is INamedTypeSymbol nt && t.SpecialType == SpecialType.None && !ShouldExclude(t)
                    ? ToolHelpers.ToSymbolInfo(nt) : null;

            var deps = new TypeDependencies(
                Type: ToolHelpers.ToSymbolInfo(type),
                FieldTypes: fieldTypes.Select(ToInfo).Where(x => x is not null).Select(x => x!).Distinct().ToList(),
                MethodParameterTypes: paramTypes.Select(ToInfo).Where(x => x is not null).Select(x => x!).Distinct().ToList(),
                MethodReturnTypes: returnTypes.Select(ToInfo).Where(x => x is not null).Select(x => x!).Distinct().ToList(),
                BaseTypes: type.BaseType is not null && !ShouldExclude(type.BaseType)
                    ? new List<SymbolInfo> { ToolHelpers.ToSymbolInfo(type.BaseType) }
                    : new List<SymbolInfo>(),
                ImplementedInterfaces: type.Interfaces
                    .Where(i => !ShouldExclude(i))
                    .Select(ToolHelpers.ToSymbolInfo)
                    .ToList(),
                TotalUniqueCount: allUnique);

            return JsonSerializer.Serialize(deps);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }
}

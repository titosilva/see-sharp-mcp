using System.ComponentModel;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using SeeSharp.Mcp.Core;
using SeeSharp.Mcp.Models;

namespace SeeSharp.Mcp.Tools;

[McpServerToolType]
public static class NavigationTools
{
    [McpServerTool(Name = "find_references")]
    [Description("Find all source locations that reference a named symbol. Searches across all projects in the solution. Returns file path, line, column, and a snippet of surrounding code for each reference.")]
    public static async Task<string> FindReferences(
        SolutionRegistry registry,
        [Description("Simple or fully-qualified symbol name (type, method, property, field).")] string symbolName,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var candidates = ResolveSymbols(handle, symbolName);
            if (candidates.Count == 0)
                return JsonSerializer.Serialize(new { message = $"No symbols found matching '{symbolName}'.", results = Array.Empty<object>() });

            var seen = new HashSet<(string, int, int)>();
            var results = new List<SymbolLocation>();

            foreach (var symbol in candidates)
            {
                var refs = await SymbolFinder.FindReferencesAsync(symbol, handle.Solution, cancellationToken).ConfigureAwait(false);
                foreach (var refGroup in refs)
                {
                    foreach (var loc in refGroup.Locations)
                    {
                        if (!loc.Location.IsInSource) continue;
                        var span = loc.Location.GetLineSpan();
                        var filePath = span.Path?.Replace('\\', '/') ?? "";
                        if (filePath.Contains("/obj/", StringComparison.OrdinalIgnoreCase)) continue;
                        var key = (filePath, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1);
                        if (!seen.Add(key)) continue;
                        results.Add(ToolHelpers.ToLocation(loc.Location, symbolName, symbol.Kind.ToString()));
                    }
                }
            }

            results.Sort((a, b) =>
            {
                var c = string.Compare(a.FilePath, b.FilePath, StringComparison.Ordinal);
                return c != 0 ? c : a.Line.CompareTo(b.Line);
            });

            return JsonSerializer.Serialize(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "go_to_definition")]
    [Description("Find where a symbol is defined. Given a symbol name (or a file path + line + column pointing to a usage), returns the declaration location: file, line, column, and the full declaration text.")]
    public static async Task<string> GoToDefinition(
        SolutionRegistry registry,
        [Description("Simple or fully-qualified symbol name.")] string? symbolName,
        [Description("Absolute path to a source file (for position-based lookup).")] string? filePath,
        [Description("1-based line number (used with filePath).")] int? line,
        [Description("1-based column number (used with filePath).")] int? column,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(symbolName) && (string.IsNullOrWhiteSpace(filePath) || line is null || column is null))
                throw new McpException("Provide either symbolName or filePath+line+column.");

            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            ISymbol? resolved = null;

            if (!string.IsNullOrWhiteSpace(symbolName))
            {
                var candidates = ResolveSymbols(handle, symbolName);
                resolved = candidates.FirstOrDefault();
            }
            else
            {
                // Position-based lookup
                var normalizedPath = Path.GetFullPath(filePath!);
                var doc = handle.Solution.Projects
                    .SelectMany(p => p.Documents)
                    .FirstOrDefault(d => string.Equals(
                        d.FilePath, normalizedPath, StringComparison.OrdinalIgnoreCase));

                if (doc is null)
                    throw new McpException($"File not found in solution: {filePath}");

                var sourceText = await doc.GetTextAsync(cancellationToken).ConfigureAwait(false);
                var textLine = sourceText.Lines[line!.Value - 1];
                var position = textLine.Start + column!.Value - 1;

                var semanticModel = await doc.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                if (semanticModel is null)
                    throw new McpException("Could not obtain semantic model for the document.");

                var root = await doc.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
                var token = root?.FindToken(position);
                if (token is not null)
                {
                    var symbolInfo = semanticModel.GetSymbolInfo(token.Value.Parent!, cancellationToken);
                    resolved = symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();
                    resolved ??= semanticModel.GetDeclaredSymbol(token.Value.Parent!, cancellationToken);
                }
            }

            if (resolved is null)
                return JsonSerializer.Serialize(new { message = $"No definition found for '{symbolName ?? filePath}'." });

            var defLoc = resolved.Locations.FirstOrDefault(l => l.IsInSource);
            if (defLoc is null)
                return JsonSerializer.Serialize(new { message = "Symbol is defined in metadata (not source)." });

            return JsonSerializer.Serialize(ToolHelpers.ToLocation(defLoc, resolved.Name, resolved.Kind.ToString()));
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "find_implementations")]
    [Description("Find all concrete classes or structs that implement a given interface, or all non-abstract classes that override an abstract class. Returns one entry per implementing type with its declaration location.")]
    public static async Task<string> FindImplementations(
        SolutionRegistry registry,
        [Description("Fully or partially qualified interface or abstract class name.")] string typeName,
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

            var found = new List<INamedTypeSymbol>();
            foreach (var symbol in matches)
            {
                if (symbol.TypeKind == TypeKind.Interface)
                {
                    CollectImplementors(handle, symbol, found, new HashSet<string>(StringComparer.Ordinal));
                }
                else if (symbol.IsAbstract)
                {
                    CollectDerivedTypes(handle, symbol, found, new HashSet<string>(StringComparer.Ordinal));
                }
                else
                {
                    // concrete — return direct subclasses
                    foreach (var sub in handle.Index.GetDirectDerivedTypes(symbol))
                        found.Add(sub);
                }
            }

            var results = found
                .Where(t => t.Locations.Any(l => l.IsInSource))
                .Select(t =>
                {
                    var loc = t.Locations.First(l => l.IsInSource);
                    return ToolHelpers.ToLocation(loc, t.ToDisplayString(), t.TypeKind.ToString());
                })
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

    [McpServerTool(Name = "find_callers")]
    [Description("Find every location in the solution that calls a specific method, constructor, or property getter/setter. Returns file, line, column, and containing method name.")]
    public static async Task<string> FindCallers(
        SolutionRegistry registry,
        [Description("Method/constructor/property name, optionally prefixed with type name (e.g. MyClass.MyMethod).")] string memberName,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var candidates = ResolveMemberSymbols(handle, memberName);
            if (candidates.Count == 0)
                return JsonSerializer.Serialize(new { message = $"No members found matching '{memberName}'." });

            var results = new List<CallSiteLocation>();
            foreach (var symbol in candidates)
            {
                var callers = await SymbolFinder.FindCallersAsync(symbol, handle.Solution, cancellationToken).ConfigureAwait(false);
                foreach (var caller in callers)
                {
                    foreach (var loc in caller.Locations)
                    {
                        if (!loc.IsInSource) continue;
                        var filePath = loc.GetLineSpan().Path?.Replace('\\', '/') ?? "";
                        if (filePath.Contains("/obj/", StringComparison.OrdinalIgnoreCase)) continue;
                        var span = loc.GetLineSpan();
                        string? snippet = null;
                        try
                        {
                            var text = loc.SourceTree?.GetText();
                            if (text is not null)
                                snippet = text.Lines[span.StartLinePosition.Line].ToString().Trim();
                        }
                        catch { /* best effort */ }
                        results.Add(new CallSiteLocation(
                            FilePath: filePath,
                            Line: span.StartLinePosition.Line + 1,
                            Column: span.StartLinePosition.Character + 1,
                            Snippet: snippet,
                            ContainingMember: caller.CallingSymbol.ToDisplayString()));
                    }
                }
            }

            results.Sort((a, b) =>
            {
                var c = string.Compare(a.FilePath, b.FilePath, StringComparison.Ordinal);
                return c != 0 ? c : a.Line.CompareTo(b.Line);
            });

            return JsonSerializer.Serialize(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "search_symbols")]
    [Description("Search for symbol declarations (types, methods, properties, fields) matching a name pattern. Supports wildcard * at start or end of pattern. Returns declaration locations across all projects.")]
    public static async Task<string> SearchSymbols(
        SolutionRegistry registry,
        [Description("Symbol name or pattern. Supports * wildcard prefix/suffix (e.g. IDocument*, *Repository).")] string pattern,
        [Description("Optional filter: 'type', 'method', 'property', 'field'. If omitted, searches all.")] string? kind,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var cap = int.TryParse(Environment.GetEnvironmentVariable("ROSLYN_NAV_SEARCH_CAP"), out var c) ? c : 100;
            var results = new List<SymbolLocation>();
            var kindFilter = kind?.ToLowerInvariant();

            if (kindFilter is null or "type")
            {
                foreach (var (name, types) in handle.Index.TypesBySimpleName)
                {
                    if (!ToolHelpers.MatchesPattern(name, pattern)) continue;
                    foreach (var type in types)
                    {
                        var loc = type.Locations.FirstOrDefault(l => l.IsInSource);
                        if (loc is null) continue;
                        results.Add(ToolHelpers.ToLocation(loc, type.ToDisplayString(), "Type"));
                        if (results.Count >= cap) break;
                    }
                    if (results.Count >= cap) break;
                }
            }

            if (kindFilter is null or "method" or "property" or "field")
            {
                foreach (var type in handle.Index.TypesByFullName.Values)
                {
                    if (results.Count >= cap) break;
                    foreach (var member in type.GetMembers())
                    {
                        if (results.Count >= cap) break;
                        if (!ToolHelpers.MatchesPattern(member.Name, pattern)) continue;
                        if (kindFilter is "method" && member is not IMethodSymbol) continue;
                        if (kindFilter is "property" && member is not IPropertySymbol) continue;
                        if (kindFilter is "field" && member is not IFieldSymbol) continue;
                        var loc = member.Locations.FirstOrDefault(l => l.IsInSource);
                        if (loc is null) continue;
                        results.Add(ToolHelpers.ToLocation(loc, member.ToDisplayString(), member.Kind.ToString()));
                    }
                }
            }

            var truncated = results.Count >= cap;
            return JsonSerializer.Serialize(new { truncated, results = results.Take(cap) });
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "find_overrides")]
    [Description("Find all overrides of a virtual or abstract method in derived classes throughout the solution.")]
    public static async Task<string> FindOverrides(
        SolutionRegistry registry,
        [Description("Method name, optionally qualified with type: BaseClass.VirtualMethod.")] string memberName,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var candidates = ResolveMemberSymbols(handle, memberName);
            var baseMethod = candidates.OfType<IMethodSymbol>().FirstOrDefault(m => m.IsVirtual || m.IsAbstract);
            if (baseMethod is null)
                return JsonSerializer.Serialize(new { message = "Symbol is not virtual or abstract", results = Array.Empty<object>() });

            var containingType = baseMethod.ContainingType;
            var derived = new List<INamedTypeSymbol>();
            CollectDerivedTypes(handle, containingType, derived, new HashSet<string>(StringComparer.Ordinal));

            var results = new List<object>();
            foreach (var type in derived)
            {
                foreach (var member in type.GetMembers(baseMethod.Name).OfType<IMethodSymbol>())
                {
                    if (!SymbolEqualityComparer.Default.Equals(member.OverriddenMethod, baseMethod) &&
                        !IsIndirectOverride(member, baseMethod)) continue;
                    var loc = member.Locations.FirstOrDefault(l => l.IsInSource);
                    if (loc is null) continue;
                    results.Add(new
                    {
                        location = ToolHelpers.ToLocation(loc, member.Name, "Method"),
                        declaringType = type.ToDisplayString()
                    });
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

    // --- helpers ---

    private static List<ISymbol> ResolveSymbols(Core.SolutionHandle handle, string name)
    {
        var results = new List<ISymbol>();
        results.AddRange(handle.Index.FindTypesByName(name));
        if (results.Count == 0)
        {
            // Try member search across all types
            foreach (var type in handle.Index.TypesByFullName.Values)
                results.AddRange(type.GetMembers(name));
        }
        return results;
    }

    private static List<ISymbol> ResolveMemberSymbols(Core.SolutionHandle handle, string memberName)
    {
        string? typePart = null, memberPart = memberName;
        var dotIdx = memberName.LastIndexOf('.');
        if (dotIdx >= 0)
        {
            typePart = memberName[..dotIdx];
            memberPart = memberName[(dotIdx + 1)..];
        }

        var results = new List<ISymbol>();
        if (typePart is not null)
        {
            foreach (var type in handle.Index.FindTypesByName(typePart))
                results.AddRange(type.GetMembers(memberPart));
        }
        else
        {
            foreach (var type in handle.Index.TypesByFullName.Values)
                results.AddRange(type.GetMembers(memberPart));
        }
        return results;
    }

    private static void CollectImplementors(
        Core.SolutionHandle handle, INamedTypeSymbol iface,
        List<INamedTypeSymbol> found, HashSet<string> visited)
    {
        var key = iface.ToDisplayString();
        if (!visited.Add(key)) return;
        foreach (var impl in handle.Index.GetDirectImplementors(iface))
        {
            found.Add(impl);
            if (impl.TypeKind == TypeKind.Interface)
                CollectImplementors(handle, impl, found, visited);
            else
                // Also collect classes that derive from this implementor
                CollectDerivedTypes(handle, impl, found, visited);
        }
    }

    private static void CollectDerivedTypes(
        Core.SolutionHandle handle, INamedTypeSymbol baseType,
        List<INamedTypeSymbol> found, HashSet<string> visited)
    {
        var key = baseType.ToDisplayString();
        if (!visited.Add(key)) return;
        foreach (var derived in handle.Index.GetDirectDerivedTypes(baseType))
        {
            found.Add(derived);
            CollectDerivedTypes(handle, derived, found, visited);
        }
    }

    private static bool IsIndirectOverride(IMethodSymbol method, IMethodSymbol target)
    {
        var current = method.OverriddenMethod;
        while (current is not null)
        {
            if (SymbolEqualityComparer.Default.Equals(current, target)) return true;
            current = current.OverriddenMethod;
        }
        return false;
    }
}

using Microsoft.CodeAnalysis;
using SeeSharp.Mcp.Models;
using ModelSymbolInfo = SeeSharp.Mcp.Models.SymbolInfo;

namespace SeeSharp.Mcp.Tools;

internal static class ToolHelpers
{
    internal static SymbolLocation ToLocation(Location loc, string symbolName, string symbolKind)
    {
        var span = loc.GetLineSpan();
        var filePath = (span.Path ?? "").Replace('\\', '/');
        var isGenerated = filePath.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || filePath.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase);
        string? snippet = null;
        try
        {
            var text = loc.SourceTree?.GetText();
            if (text is not null)
            {
                var line = span.StartLinePosition.Line;
                if (line >= 0 && line < text.Lines.Count)
                    snippet = text.Lines[line].ToString().Trim();
            }
        }
        catch { /* best-effort */ }

        return new SymbolLocation(
            FilePath: filePath,
            Line: span.StartLinePosition.Line + 1,
            Column: span.StartLinePosition.Character + 1,
            EndLine: span.EndLinePosition.Line + 1,
            EndColumn: span.EndLinePosition.Character + 1,
            Snippet: snippet,
            SymbolName: symbolName,
            SymbolKind: symbolKind,
            IsGenerated: isGenerated);
    }

    internal static SymbolLocation? FirstSourceLocation(ISymbol symbol)
    {
        var loc = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return loc is null ? null : ToLocation(loc, symbol.Name, symbol.Kind.ToString());
    }

    internal static ModelSymbolInfo ToSymbolInfo(ISymbol symbol)
    {
        string? xmlDoc = null;
        try { xmlDoc = symbol.GetDocumentationCommentXml()?.Trim(); }
        catch { /* best effort */ }

        return new ModelSymbolInfo(
            Name: symbol.Name,
            FullName: symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            Kind: symbol.Kind.ToString(),
            Accessibility: symbol.DeclaredAccessibility.ToString(),
            IsStatic: symbol.IsStatic,
            ContainingType: symbol.ContainingType?.ToDisplayString(),
            ContainingNamespace: symbol.ContainingNamespace?.ToDisplayString(),
            DeclaringAssembly: symbol.ContainingAssembly?.Name ?? "",
            Attributes: symbol.GetAttributes()
                .Select(a => a.AttributeClass?.ToDisplayString() ?? "")
                .Where(a => a.Length > 0)
                .ToList(),
            DocumentationComment: string.IsNullOrWhiteSpace(xmlDoc) ? null : xmlDoc,
            DeclarationLocation: FirstSourceLocation(symbol));
    }

    internal static string NormalizePath(string path) =>
        Path.GetFullPath(path).Replace('\\', '/');

    internal static bool MatchesPattern(string name, string pattern)
    {
        if (pattern == "*") return true;
        if (pattern.StartsWith("*") && pattern.EndsWith("*"))
            return name.Contains(pattern[1..^1], StringComparison.OrdinalIgnoreCase);
        if (pattern.StartsWith("*"))
            return name.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase);
        if (pattern.EndsWith("*"))
            return name.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase);
        return string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase);
    }
}

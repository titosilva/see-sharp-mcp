using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using SeeSharp.Mcp.Core;
using SeeSharp.Mcp.Models;

namespace SeeSharp.Mcp.Tools;

[McpServerToolType]
public static class DiagnosticsTools
{
    [McpServerTool(Name = "get_diagnostics")]
    [Description("Get compiler errors and warnings for a specific file or an entire project. Returns severity, error code, message, and source location for each diagnostic.")]
    public static async Task<string> GetDiagnostics(
        SolutionRegistry registry,
        [Description("Absolute path to a specific .cs file. If omitted, scopes to the project.")] string? filePath,
        [Description("Project name (as in .csproj filename without extension). Required if filePath is omitted.")] string? projectName,
        [Description("Filter by severity: 'error', 'warning', 'info'. If omitted, returns all.")] string? severity,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            IEnumerable<Diagnostic> diags;

            if (!string.IsNullOrWhiteSpace(filePath))
            {
                var normalized = Path.GetFullPath(filePath);
                var doc = handle.Solution.Projects
                    .SelectMany(p => p.Documents)
                    .FirstOrDefault(d => string.Equals(d.FilePath, normalized, StringComparison.OrdinalIgnoreCase));
                if (doc is null) throw new McpException($"File not found in solution: {filePath}");

                var sm = await doc.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                if (sm is null) throw new McpException("Could not obtain semantic model.");
                diags = sm.GetDiagnostics(cancellationToken: cancellationToken);
            }
            else if (!string.IsNullOrWhiteSpace(projectName))
            {
                var project = FindProject(handle, projectName!);
                var compilation = handle.GetCompilation(project.Id);
                if (compilation is null) throw new McpException($"Project '{projectName}' has not been compiled yet.");
                diags = compilation.GetDiagnostics(cancellationToken)
                    .Where(d => d.Location.IsInSource);
            }
            else
            {
                throw new McpException("Provide either filePath or projectName.");
            }

            var results = MapAndFilter(diags, severity);
            return JsonSerializer.Serialize(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "get_analyzer_diagnostics")]
    [Description("Run Roslyn code analyzers on a project and return their diagnostics. This includes Microsoft .NET recommended analyzer rules (CA-prefixed rules) and any analyzers referenced by the project's NuGet packages.")]
    public static async Task<string> GetAnalyzerDiagnostics(
        SolutionRegistry registry,
        [Description("Project name (as in .csproj filename without extension).")] string projectName,
        [Description("Comma-separated list of diagnostic IDs to filter (e.g. 'CA1822,CA2000'). If omitted, returns all.")] string? analyzerIds,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var project = FindProject(handle, projectName);
            var compilation = handle.GetCompilation(project.Id);
            if (compilation is null) throw new McpException($"Project '{projectName}' has not been compiled yet.");

            var analyzers = project.AnalyzerReferences
                .SelectMany(r => r.GetAnalyzers(LanguageNames.CSharp))
                .ToImmutableArray();

            if (analyzers.IsEmpty)
                return JsonSerializer.Serialize(new { message = "No analyzers found for project.", results = Array.Empty<object>() });

            var withAnalyzers = compilation.WithAnalyzers(analyzers);
            var analyzerDiags = await withAnalyzers.GetAnalyzerDiagnosticsAsync(cancellationToken).ConfigureAwait(false);

            IEnumerable<Diagnostic> filtered = analyzerDiags;
            if (!string.IsNullOrWhiteSpace(analyzerIds))
            {
                var ids = analyzerIds!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                filtered = filtered.Where(d => ids.Contains(d.Id));
            }

            return JsonSerializer.Serialize(MapAndFilter(filtered, null));
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "get_document_diagnostics")]
    [Description("Get all diagnostics (compiler errors, warnings, and analyzer findings) for a single source file, in a single call. Combines compiler and analyzer diagnostics.")]
    public static async Task<string> GetDocumentDiagnostics(
        SolutionRegistry registry,
        [Description("Absolute path to the .cs file.")] string filePath,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            await handle.WhenReadyAsync(cancellationToken).ConfigureAwait(false);

            var normalized = Path.GetFullPath(filePath);
            var doc = handle.Solution.Projects
                .SelectMany(p => p.Documents)
                .FirstOrDefault(d => string.Equals(d.FilePath, normalized, StringComparison.OrdinalIgnoreCase));
            if (doc is null) throw new McpException($"File not found in solution: {filePath}");

            var sm = await doc.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (sm is null) throw new McpException("Could not obtain semantic model.");

            var compilerDiags = sm.GetDiagnostics(cancellationToken: cancellationToken);

            var project = handle.Solution.GetProject(doc.Project.Id);
            var compilation = handle.GetCompilation(doc.Project.Id);
            IEnumerable<Diagnostic> analyzerDiags = Array.Empty<Diagnostic>();

            if (compilation is not null && project is not null)
            {
                var analyzers = project.AnalyzerReferences
                    .SelectMany(r => r.GetAnalyzers(LanguageNames.CSharp))
                    .ToImmutableArray();

                if (!analyzers.IsEmpty)
                {
                    var withAnalyzers = compilation.WithAnalyzers(analyzers);
                    analyzerDiags = await withAnalyzers.GetAnalyzerSemanticDiagnosticsAsync(sm, null, cancellationToken).ConfigureAwait(false);
                }
            }

            var all = compilerDiags.Concat(analyzerDiags);
            var deduped = all
                .Where(d => d.Location.IsInSource)
                .GroupBy(d => (d.Id, d.Location.GetLineSpan().Path, d.Location.GetLineSpan().StartLinePosition))
                .Select(g => g.First())
                .OrderBy(d => d.Location.GetLineSpan().StartLinePosition.Line);

            return JsonSerializer.Serialize(MapAndFilter(deduped, null));
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    // --- helpers ---

    private static Project FindProject(SolutionHandle handle, string projectName)
    {
        var project = handle.Solution.Projects.FirstOrDefault(p =>
            string.Equals(Path.GetFileNameWithoutExtension(p.FilePath), projectName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase));
        if (project is null)
            throw new McpException($"Project '{projectName}' not found in solution.");
        return project;
    }

    private static List<DiagnosticEntry> MapAndFilter(IEnumerable<Diagnostic> diags, string? severity)
    {
        var sevFilter = severity?.ToLowerInvariant();
        return diags
            .Where(d => sevFilter is null || d.Severity.ToString().Equals(sevFilter, StringComparison.OrdinalIgnoreCase))
            .Select(d =>
            {
                var span = d.Location.GetLineSpan();
                return new DiagnosticEntry(
                    Id: d.Id,
                    Severity: d.Severity.ToString(),
                    Message: d.GetMessage(),
                    FilePath: (span.Path ?? "").Replace('\\', '/'),
                    Line: span.StartLinePosition.Line + 1,
                    Column: span.StartLinePosition.Character + 1,
                    EndLine: span.EndLinePosition.Line + 1,
                    EndColumn: span.EndLinePosition.Character + 1,
                    HelpLink: d.Descriptor.HelpLinkUri);
            })
            .OrderBy(d => d.FilePath)
            .ThenBy(d => d.Line)
            .ThenByDescending(d => d.Severity)
            .ToList();
    }
}

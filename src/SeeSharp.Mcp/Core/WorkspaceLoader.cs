using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace SeeSharp.Mcp.Core;

public static class WorkspaceLoader
{
    public static async Task<(Solution Solution, ImmutableArray<WorkspaceDiagnostic> Warnings)>
        LoadAsync(string solutionPath, CancellationToken ct)
    {
        var warnings = new List<WorkspaceDiagnostic>();
        var properties = new Dictionary<string, string> { ["Configuration"] = "Debug" };
        var workspace = MSBuildWorkspace.Create(properties);
        try
        {
            workspace.RegisterWorkspaceFailedHandler(e => warnings.Add(e.Diagnostic));
            var solution = await workspace.OpenSolutionAsync(solutionPath, cancellationToken: ct).ConfigureAwait(false);
            return (solution, warnings.ToImmutableArray());
        }
        finally
        {
            workspace.Dispose();
        }
    }
}

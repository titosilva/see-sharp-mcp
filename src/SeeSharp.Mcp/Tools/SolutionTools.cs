using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using SeeSharp.Mcp.Core;
using SeeSharp.Mcp.Models;

namespace SeeSharp.Mcp.Tools;

[McpServerToolType]
public static class SolutionTools
{
    [McpServerTool(Name = "load_solution")]
    [Description("Load a .sln or .slnx solution file from the given path. The solution is compiled in the background. Subsequent tool calls targeting this path will use the cached workspace. Returns loading status.")]
    public static async Task<string> LoadSolution(
        SolutionRegistry registry,
        [Description("Absolute path to the .sln or .slnx file.")] string solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var (status, _) = await registry.LoadAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Serialize(status);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "get_solution_status")]
    [Description("Get the current load status of a solution: whether compilation is complete, how many projects and files it contains, and any workspace warnings.")]
    public static async Task<string> GetSolutionStatus(
        SolutionRegistry registry,
        [Description("Absolute path to the .sln or .slnx file. If omitted, uses the most recently loaded solution.")] string? solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var handle = await registry.GetHandleAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            var status = new SolutionStatus(
                SolutionPath: handle.SolutionPath.Replace('\\', '/'),
                IsReady: handle.IsReady,
                ProjectCount: handle.ProjectCount,
                DocumentCount: handle.DocumentCount,
                ErrorCount: handle.ErrorCount,
                WarningCount: handle.WarningCount,
                Warnings: handle.WorkspaceWarnings.ToList(),
                LoadedAt: handle.LoadedAt,
                LastAccessedAt: handle.LastAccessedAt);
            return JsonSerializer.Serialize(status);
        }
        catch (OperationCanceledException) { throw; }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "list_solutions")]
    [Description("List all solutions currently loaded in memory, with their paths and load status.")]
    public static string ListSolutions(SolutionRegistry registry)
    {
        try
        {
            return JsonSerializer.Serialize(registry.ListLoaded());
        }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }

    [McpServerTool(Name = "unload_solution")]
    [Description("Unload a solution from memory to free resources. The solution will be reloaded from disk on the next tool call that targets it.")]
    public static async Task<string> UnloadSolution(
        SolutionRegistry registry,
        [Description("Absolute path to the .sln or .slnx file.")] string solutionPath,
        CancellationToken cancellationToken)
    {
        try
        {
            await registry.UnloadAsync(solutionPath).ConfigureAwait(false);
            return "\"Solution unloaded.\"";
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new McpException($"Internal error: {ex.Message}. Check server logs for details.");
        }
    }
}

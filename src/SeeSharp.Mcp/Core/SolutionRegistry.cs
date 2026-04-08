using System.Collections.Immutable;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Microsoft.Extensions.Logging;
using SeeSharp.Mcp.Models;

namespace SeeSharp.Mcp.Core;

public sealed class SolutionRegistry : IAsyncDisposable
{
    private readonly ILogger<SolutionRegistry> _logger;
    private readonly int _maxSolutions;
    private readonly SemaphoreSlim _lock = new(1, 1);

    // LRU order: front = most recent
    private readonly LinkedList<string> _lruOrder = new();
    private readonly Dictionary<string, (SolutionHandle Handle, LinkedListNode<string> Node)> _handles
        = new(StringComparer.OrdinalIgnoreCase);

    public string? ActivePath { get; private set; }

    public SolutionRegistry(ILogger<SolutionRegistry> logger)
    {
        _logger = logger;
        _maxSolutions = int.TryParse(
            Environment.GetEnvironmentVariable("ROSLYN_NAV_MAX_SOLUTIONS"), out var n) && n > 0 ? n : 3;
    }

    public async Task<SolutionHandle> GetHandleAsync(string? solutionPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(solutionPath))
        {
            if (ActivePath is null)
                throw new McpException("No solution is loaded. Call load_solution with the path to your .sln file first.");
            solutionPath = ActivePath;
        }

        var normalized = Path.GetFullPath(solutionPath);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_handles.TryGetValue(normalized, out var existing))
            {
                // Move to front (most recently used)
                _lruOrder.Remove(existing.Node);
                _lruOrder.AddFirst(existing.Node);
                ActivePath = normalized;
                return existing.Handle;
            }
        }
        finally { _lock.Release(); }

        // Not loaded yet — load it
        return (await LoadAsync(normalized, ct).ConfigureAwait(false)).Handle;
    }

    public async Task<(SolutionStatus Status, SolutionHandle Handle)> LoadAsync(string solutionPath, CancellationToken ct)
    {
        var normalized = Path.GetFullPath(solutionPath);
        _logger.LogInformation("Loading solution {Path}", normalized);

        var (solution, warnings) = await WorkspaceLoader.LoadAsync(normalized, ct).ConfigureAwait(false);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // If already exists, dispose old handle
            if (_handles.TryGetValue(normalized, out var old))
            {
                _lruOrder.Remove(old.Node);
                _handles.Remove(normalized);
                await old.Handle.DisposeAsync().ConfigureAwait(false);
            }

            // Evict LRU if at capacity
            while (_handles.Count >= _maxSolutions && _lruOrder.Last is not null)
            {
                var lruKey = _lruOrder.Last.Value;
                _lruOrder.RemoveLast();
                if (_handles.Remove(lruKey, out var evicted))
                {
                    _logger.LogInformation("Evicting LRU solution {Path}", lruKey);
                    await evicted.Handle.DisposeAsync().ConfigureAwait(false);
                    if (ActivePath == lruKey) ActivePath = null;
                }
            }

            var handle = new SolutionHandle(normalized, solution, warnings, _logger);
            var node = _lruOrder.AddFirst(normalized);
            _handles[normalized] = (handle, node);
            ActivePath = normalized;

            handle.StartCompilation();

            var status = BuildStatus(handle);
            return (status, handle);
        }
        finally { _lock.Release(); }
    }

    public async Task UnloadAsync(string solutionPath)
    {
        var normalized = Path.GetFullPath(solutionPath);

        await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_handles.Remove(normalized, out var entry))
            {
                _lruOrder.Remove(entry.Node);
                if (ActivePath == normalized)
                    ActivePath = _lruOrder.First?.Value;
                await entry.Handle.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally { _lock.Release(); }
    }

    public IReadOnlyList<SolutionStatus> ListLoaded()
    {
        _lock.Wait();
        try
        {
            return _handles.Values.Select(e => BuildStatus(e.Handle)).ToList();
        }
        finally { _lock.Release(); }
    }

    private static SolutionStatus BuildStatus(SolutionHandle h) => new(
        SolutionPath: h.SolutionPath.Replace('\\', '/'),
        IsReady: h.IsReady,
        ProjectCount: h.ProjectCount,
        DocumentCount: h.DocumentCount,
        ErrorCount: h.ErrorCount,
        WarningCount: h.WarningCount,
        Warnings: h.WorkspaceWarnings.ToList(),
        LoadedAt: h.LoadedAt,
        LastAccessedAt: h.LastAccessedAt);

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            foreach (var entry in _handles.Values)
                await entry.Handle.DisposeAsync().ConfigureAwait(false);
            _handles.Clear();
            _lruOrder.Clear();
        }
        finally
        {
            _lock.Release();
            _lock.Dispose();
        }
    }
}

using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

namespace SeeSharp.Mcp.Core;

public sealed class SolutionHandle : IAsyncDisposable
{
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly SemaphoreSlim _stateLock = new(1, 1);
    private readonly TaskCompletionSource _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Solution _solution;
    private ConcurrentDictionary<ProjectId, Compilation> _compilations = new();
    private SymbolIndex? _index;
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounceTimer;
    private readonly HashSet<string> _pendingChanges = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _debLock = new(1, 1);

    private int _errorCount;
    private int _warningCount;
    private List<string> _warnings;

    public string SolutionPath { get; }
    public DateTime LoadedAt { get; } = DateTime.UtcNow;
    public DateTime LastAccessedAt { get; private set; } = DateTime.UtcNow;
    public bool IsReady { get; private set; }
    public IReadOnlyList<string> WorkspaceWarnings => _warnings;

    public SolutionHandle(string solutionPath, Solution solution,
        ImmutableArray<WorkspaceDiagnostic> warnings, ILogger logger)
    {
        SolutionPath = solutionPath;
        _solution = solution;
        _logger = logger;
        _warnings = warnings.Select(w => w.Message).ToList();
    }

    public void StartCompilation()
    {
        _ = Task.Run(() => CompileAllAsync(_lifetimeCts.Token), _lifetimeCts.Token);
    }

    private async Task CompileAllAsync(CancellationToken ct)
    {
        try
        {
            var solution = _solution;
            var levels = BuildCompilationLevels(solution);
            var compilations = new ConcurrentDictionary<ProjectId, Compilation>();
            int errors = 0, warnings = 0;

            foreach (var level in levels)
            {
                ct.ThrowIfCancellationRequested();
                await Task.WhenAll(level.Select(async projectId =>
                {
                    try
                    {
                        var project = solution.GetProject(projectId);
                        if (project is null) return;
                        var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
                        if (compilation is not null)
                        {
                            compilations[projectId] = compilation;
                            var diags = compilation.GetDiagnostics(ct);
                            Interlocked.Add(ref errors, diags.Count(d => d.Severity == DiagnosticSeverity.Error));
                            Interlocked.Add(ref warnings, diags.Count(d => d.Severity == DiagnosticSeverity.Warning));
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Failed to compile project {ProjectId}", projectId);
                    }
                })).ConfigureAwait(false);
            }

            _errorCount = errors;
            _warningCount = warnings;

            var index = await SymbolIndex.BuildAsync(compilations, ct).ConfigureAwait(false);

            await _stateLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                _compilations = compilations;
                _index = index;
                IsReady = true;
            }
            finally { _stateLock.Release(); }

            _readyTcs.TrySetResult();
            _logger.LogInformation("Solution {Path} compiled: {Projects} projects, {Errors} errors",
                SolutionPath, compilations.Count, errors);

            StartWatcher();
        }
        catch (OperationCanceledException)
        {
            _readyTcs.TrySetCanceled();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fatal error compiling {Path}", SolutionPath);
            _readyTcs.TrySetException(ex);
        }
    }

    private static List<List<ProjectId>> BuildCompilationLevels(Solution solution)
    {
        var projectRefs = solution.Projects.ToDictionary(
            p => p.Id,
            p => p.ProjectReferences.Select(r => r.ProjectId).ToHashSet());

        var levels = new List<List<ProjectId>>();
        var assigned = new HashSet<ProjectId>();

        while (assigned.Count < projectRefs.Count)
        {
            var level = projectRefs
                .Where(kv => !assigned.Contains(kv.Key) && kv.Value.All(dep => assigned.Contains(dep)))
                .Select(kv => kv.Key)
                .ToList();

            if (level.Count == 0) break; // circular refs guard
            levels.Add(level);
            foreach (var id in level) assigned.Add(id);
        }

        return levels;
    }

    private void StartWatcher()
    {
        var root = Path.GetDirectoryName(SolutionPath);
        if (root is null) return;

        _watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };
        _watcher.Changed += OnFileChanged;
        _watcher.Created += OnFileChanged;
        _watcher.Renamed += (s, e) => OnFileChanged(s, e);
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        var path = e.FullPath;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".cs" or ".csproj" or ".props" or ".targets")) return;

        _debLock.Wait();
        try { _pendingChanges.Add(path); }
        finally { _debLock.Release(); }

        var debounceMs = int.TryParse(
            Environment.GetEnvironmentVariable("ROSLYN_NAV_DEBOUNCE_MS"), out var ms) ? ms : 300;
        _debounceTimer?.Dispose();
        _debounceTimer = new System.Threading.Timer(_ => ProcessPendingChanges(),
            null, debounceMs, Timeout.Infinite);
    }

    private void ProcessPendingChanges()
    {
        HashSet<string> changes;
        _debLock.Wait();
        try
        {
            changes = new HashSet<string>(_pendingChanges, StringComparer.OrdinalIgnoreCase);
            _pendingChanges.Clear();
        }
        finally { _debLock.Release(); }

        _ = Task.Run(async () =>
        {
            var ct = _lifetimeCts.Token;
            try
            {
                var hasCsprojChange = changes.Any(p =>
                {
                    var ext = Path.GetExtension(p).ToLowerInvariant();
                    return ext is ".csproj" or ".props" or ".targets";
                });

                if (hasCsprojChange)
                {
                    _logger.LogInformation("Project file changed — triggering full reload of {Path}", SolutionPath);
                    IsReady = false;
                    var (newSolution, newWarnings) = await WorkspaceLoader.LoadAsync(SolutionPath, ct).ConfigureAwait(false);
                    await _stateLock.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        _solution = newSolution;
                        _warnings = newWarnings.Select(w => w.Message).ToList();
                        _compilations.Clear();
                        _index = null;
                    }
                    finally { _stateLock.Release(); }
                    await CompileAllAsync(ct).ConfigureAwait(false);
                    return;
                }

                // Incremental CS update
                var solution = _solution;
                var changedDocIds = new HashSet<DocumentId>();
                foreach (var filePath in changes.Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
                {
                    var doc = solution.Projects
                        .SelectMany(p => p.Documents)
                        .FirstOrDefault(d => string.Equals(d.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
                    if (doc is null) continue;
                    var text = SourceText.From(await File.ReadAllTextAsync(filePath, ct).ConfigureAwait(false));
                    solution = solution.WithDocumentText(doc.Id, text);
                    changedDocIds.Add(doc.Id);
                }

                if (changedDocIds.Count == 0) return;

                var affectedProjectIds = changedDocIds
                    .Select(id => id.ProjectId)
                    .Distinct()
                    .ToList();

                await _stateLock.WaitAsync(ct).ConfigureAwait(false);
                try { _solution = solution; }
                finally { _stateLock.Release(); }

                await Task.WhenAll(affectedProjectIds.Select(async projectId =>
                {
                    var project = solution.GetProject(projectId);
                    if (project is null) return;
                    var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
                    if (compilation is not null)
                        _compilations[projectId] = compilation;
                })).ConfigureAwait(false);

                var newIndex = await SymbolIndex.BuildAsync(_compilations, ct).ConfigureAwait(false);
                await _stateLock.WaitAsync(ct).ConfigureAwait(false);
                try { _index = newIndex; }
                finally { _stateLock.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error processing file changes for {Path}", SolutionPath);
            }
        });
    }

    public Task WhenReadyAsync(CancellationToken ct)
    {
        LastAccessedAt = DateTime.UtcNow;
        return _readyTcs.Task.WaitAsync(ct);
    }

    public SymbolIndex Index
    {
        get
        {
            LastAccessedAt = DateTime.UtcNow;
            return _index ?? throw new InvalidOperationException("Solution not yet compiled.");
        }
    }

    public Solution Solution
    {
        get
        {
            LastAccessedAt = DateTime.UtcNow;
            return _solution;
        }
    }

    public Compilation? GetCompilation(ProjectId projectId)
    {
        LastAccessedAt = DateTime.UtcNow;
        _compilations.TryGetValue(projectId, out var comp);
        return comp;
    }

    public int ErrorCount => _errorCount;
    public int WarningCount => _warningCount;
    public int DocumentCount => _solution.Projects.Sum(p => p.DocumentIds.Count);
    public int ProjectCount => _solution.ProjectIds.Count;

    public async ValueTask DisposeAsync()
    {
        await _lifetimeCts.CancelAsync().ConfigureAwait(false);
        _watcher?.Dispose();
        _debounceTimer?.Dispose();
        _lifetimeCts.Dispose();
        _stateLock.Dispose();
        _debLock.Dispose();
        _compilations.Clear();
        _index = null;
    }
}

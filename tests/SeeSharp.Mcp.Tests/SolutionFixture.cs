using Microsoft.Build.Locator;
using Microsoft.Extensions.Logging.Abstractions;
using SeeSharp.Mcp.Core;
using Xunit;

namespace SeeSharp.Mcp.Tests;

/// <summary>
/// Shared fixture that loads TestSolution once for the entire test run.
/// MSBuildLocator.RegisterDefaults() must be called before any Roslyn workspace is opened.
/// </summary>
public sealed class SolutionFixture : IAsyncLifetime
{
    public SolutionRegistry Registry { get; private set; } = null!;
    public string SolutionPath { get; private set; } = null!;

    static SolutionFixture()
    {
        if (MSBuildLocator.IsRegistered) return;

        // RegisterDefaults() may fail on newer SDK versions not yet known to MSBuildLocator.
        // Fall back to explicit path registration using the installed SDK.
        var instances = MSBuildLocator.QueryVisualStudioInstances().ToArray();
        if (instances.Length > 0)
        {
            MSBuildLocator.RegisterInstance(instances.OrderByDescending(i => i.Version).First());
            return;
        }

        // Manual fallback: find SDK directory
        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        var sdkParent = Path.Combine(dotnetRoot, "sdk");
        if (Directory.Exists(sdkParent))
        {
            var latest = Directory.GetDirectories(sdkParent)
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (latest is not null)
            {
                MSBuildLocator.RegisterMSBuildPath(latest);
                return;
            }
        }

        MSBuildLocator.RegisterDefaults(); // last resort — will throw if still nothing found
    }

    public async Task InitializeAsync()
    {
        // dotnet new sln on .NET 10 creates .slnx; fall back to .sln if .slnx not found
        var slnxPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "Fixtures", "TestSolution", "TestSolution.slnx"));
        var slnPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "Fixtures", "TestSolution", "TestSolution.sln"));
        SolutionPath = File.Exists(slnxPath) ? slnxPath : slnPath;

        Registry = new SolutionRegistry(NullLogger<SolutionRegistry>.Instance);
        var (_, handle) = await Registry.LoadAsync(SolutionPath, CancellationToken.None);
        await handle.WhenReadyAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await Registry.DisposeAsync();
    }
}

[CollectionDefinition("Solution")]
public sealed class SolutionCollection : ICollectionFixture<SolutionFixture> { }

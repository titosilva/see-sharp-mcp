using Microsoft.Build.Locator;

namespace SeeSharp.Mcp;

// Isolated in its own file with no Roslyn imports — required so that MSBuildLocator.RegisterDefaults()
// executes before any Roslyn assembly is loaded into the process.
internal static class Bootstrapper
{
    internal static void RegisterMsBuild() => MSBuildLocator.RegisterDefaults();
}

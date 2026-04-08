// IMPORTANT: MSBuildLocator.RegisterDefaults() must be called before ANY Roslyn type is loaded.
// It is isolated in its own method with no Roslyn imports to prevent premature assembly loading.
using SeeSharp.Mcp;

Bootstrapper.RegisterMsBuild();
await McpHost.RunAsync(args);

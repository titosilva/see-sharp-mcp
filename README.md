# see-sharp-mcp

A Roslyn-powered [Model Context Protocol](https://modelcontextprotocol.io) server that gives LLM agents semantic understanding of C# codebases — find references, navigate to definitions, inspect type hierarchies, and surface compiler diagnostics, all backed by the same analysis engine as Visual Studio.

Supports multiple solutions loaded simultaneously with LRU eviction and background compilation with live file watching.

## Requirements

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9) — the full SDK is required, not just the runtime. The server uses MSBuild at runtime (via `MSBuildLocator`) to evaluate `.csproj` files; there is no MSBuild-free alternative for loading real C# solutions.

## Available Tools

| Tool | Description |
|---|---|
| `load_solution` | Load a `.sln` / `.slnx` file and compile it in the background |
| `get_solution_status` | Check compilation status, error/warning counts |
| `find_references` | Find all usages of a type or member |
| `go_to_definition` | Locate the declaration of a symbol |
| `find_implementations` | Find all implementors or subtypes |
| `find_callers` | Find all call sites of a method |
| `get_type_hierarchy` | Inspect base chain, interfaces, and subtypes |
| `get_type_members` | List members with full signatures |
| `get_diagnostics` | Retrieve compiler errors and warnings |
| `get_analyzer_diagnostics` | Retrieve static analyzer diagnostics |

## Installation

See [USAGE.md](USAGE.md) for installation and MCP host configuration instructions.

## Building and Packing

```powershell
# Build
dotnet build SeeSharp.Mcp.slnx -c Release

# Run tests
dotnet test

# Pack (produces nupkgs/SeeSharp.Mcp.<version>.nupkg)
.\Scripts\pack.ps1

# Install globally from local feed
.\Scripts\install.ps1
```

## Publishing to NuGet.org

```powershell
$env:NUGET_API_KEY = 'your_api_key'
.\Scripts\publish.ps1
```

Bump `<Version>` in `src/SeeSharp.Mcp/SeeSharp.Mcp.csproj` before each release.

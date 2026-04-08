# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

**see-sharp-mcp** is a Roslyn-powered MCP (Model Context Protocol) server that provides semantic navigation, diagnostics, and type analysis for C# solutions. It runs as a stdio-transport MCP server, communicating over stdin/stdout — logs go to stderr only.

## Commands

```bash
# Build
dotnet build SeeSharp.Mcp.slnx

# Run all tests
dotnet test

# Run a specific test class
dotnet test --filter "SeeSharp.Mcp.Tests.Tools.NavigationToolsTests"

# Run tests with verbose output
dotnet test --logger "console;verbosity=detailed"

# Publish release build
dotnet publish src/SeeSharp.Mcp/SeeSharp.Mcp.csproj -c Release
```

## Architecture

### Entry Point & Startup Order (Critical)

`Program.cs` → `Bootstrapper.RegisterMsBuild()` → `McpHost.RunAsync()`

`Bootstrapper.cs` **must** call `MSBuildLocator.RegisterDefaults()` before any Roslyn types are loaded. It is intentionally isolated in its own file to prevent premature assembly loading. Do not move or inline this logic.

`McpHost.cs` sets up .NET hosting with DI, registers `SolutionRegistry` as a singleton, and loads all MCP tool classes from the assembly via `WithToolsFromAssembly()`.

### Core Layer (`src/SeeSharp.Mcp/Core/`)

- **`SolutionRegistry`** — Central manager for multiple solutions. Implements LRU eviction (max 3 by default, configurable via `ROSLYN_NAV_MAX_SOLUTIONS`). All state access is protected by `SemaphoreSlim`. Tracks which solution is "active."
- **`SolutionHandle`** — Manages one loaded solution: background compilation, incremental recompilation, and file watching (`.cs`, `.csproj`, `.props`, `.targets`). Debounce is configurable via `ROSLYN_NAV_DEBOUNCE_MS` (default 300ms).
- **`SymbolIndex`** — Indexes types by simple name, full name, attribute, base class, and interface. Deduplicates symbols that appear in multiple project compilations.
- **`WorkspaceLoader`** — Loads `.sln`/`.slnx` files via `MSBuildWorkspace` and captures diagnostics.
- **`LruCache<TKey, TValue>`** — Thread-safe generic LRU cache with eviction callbacks.

### Tools Layer (`src/SeeSharp.Mcp/Tools/`)

MCP endpoints are defined as methods decorated with `[McpServerTool]` on classes decorated with `[McpServerToolType]`:

| Class | MCP Tools |
|---|---|
| `SolutionTools` | `load_solution`, `get_solution_status`, `list_solutions`, `unload_solution` |
| `NavigationTools` | `find_references`, `go_to_definition`, `find_implementations`, `find_callers` |
| `TypeAnalysisTools` | `get_type_hierarchy`, `get_type_members`, `get_type_dependencies`, `find_attribute_usage` |
| `DiagnosticsTools` | `get_diagnostics`, `get_analyzer_diagnostics` |

`ToolHelpers.cs` contains shared symbol-to-model conversion and location extraction used by all tool classes.

### Models (`src/SeeSharp.Mcp/Models/`)

C# records used for JSON serialization of MCP responses: `SymbolInfo`, `SymbolLocation`, `TypeHierarchy`, `SolutionStatus`, `DiagnosticEntry`, `TypeDependencies`, `TypeMember`, `CallSiteLocation`, `AttributeUsageResult`.

## Tests

Tests use xUnit and are in `tests/SeeSharp.Mcp.Tests/`. The `SolutionFixture` class (implements `IAsyncLifetime`) loads a shared test solution once for the entire test run and handles `MSBuildLocator` registration — tests that need a loaded solution implement `IClassFixture<SolutionFixture>`.

The fixture solution is at `tests/SeeSharp.Mcp.Tests/Fixtures/TestSolution/` and contains two projects:
- **Core**: `IAnimal`, `Animal`, `Dog`, `Cat`, `TagAttribute`
- **App**: `AnimalService`, `Program` (cross-project consumer)

## Environment Variables

| Variable | Default | Purpose |
|---|---|---|
| `ROSLYN_NAV_MAX_SOLUTIONS` | `3` | Max solutions in LRU cache |
| `ROSLYN_NAV_DEBOUNCE_MS` | `300` | File change debounce (ms) |
| `ROSLYN_NAV_SUBTYPE_CAP` | `50` | Max subtypes returned per query |

## MCP Server Configuration

The server metadata is in `.mcp/server.json`. Transport is stdio — **never write to stdout** in server code; all logging must go to stderr.

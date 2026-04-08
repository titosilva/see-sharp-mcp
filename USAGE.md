# Usage

## Requirements

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9) — both the runtime and the SDK are required. The SDK must be discoverable on the machine because the server uses MSBuild (via `MSBuildLocator`) to evaluate `.csproj` files at runtime. Installing only the runtime is not sufficient.

---

## Installation

### From local feed

Use this method during development or to share within your team without publishing to NuGet.org.

**1. Build and pack**

```powershell
dotnet build SeeSharp.Mcp.slnx -c Release
.\Scripts\pack.ps1
```

**2. Install globally from the local feed**

```powershell
.\Scripts\install.ps1
```

Re-running `install.ps1` after a new pack automatically updates the existing installation.

**3. Verify**

```powershell
see-sharp-mcp --version
```

---

### From NuGet.org

> Package source to be added once published.

**Install**

```powershell
dotnet tool install -g SeeSharp.Mcp
```

**Update**

```powershell
dotnet tool update -g SeeSharp.Mcp
```

**Uninstall**

```powershell
dotnet tool uninstall -g SeeSharp.Mcp
```

---

## Configuring the MCP server

### Claude Code

Add the server via the CLI:

```powershell
claude mcp add see-sharp-mcp see-sharp-mcp
```

Or add it manually to `~/.claude.json`:

```json
{
  "mcpServers": {
    "see-sharp-mcp": {
      "command": "see-sharp-mcp"
    }
  }
}
```

### VS Code

Add a `.vscode/mcp.json` file to your workspace:

```json
{
  "servers": {
    "see-sharp-mcp": {
      "type": "stdio",
      "command": "see-sharp-mcp"
    }
  }
}
```

---

## Loading a solution

Once the server is running inside your MCP host, call `load_solution` with the absolute path to your `.sln` or `.slnx` file:

```
load_solution("C:/Projects/MyApp/MyApp.sln")
```

Compilation runs in the background. Use `get_solution_status` to check when it is ready before issuing navigation or diagnostic queries.

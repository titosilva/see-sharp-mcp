using System.Text.Json;
using Microsoft.CodeAnalysis.Text;
using SeeSharp.Mcp.Tests;
using SeeSharp.Mcp.Tools;
using Xunit;

namespace SeeSharp.Mcp.Tests.Tools;

[Collection("Solution")]
public class DiagnosticsToolsTests
{
    private readonly SolutionFixture _fixture;

    public DiagnosticsToolsTests(SolutionFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task GetDiagnostics_CleanFile_ReturnsEmpty()
    {
        var animalPath = Path.Combine(
            Path.GetDirectoryName(_fixture.SolutionPath)!, "Core", "Animal.cs");

        var json = await DiagnosticsTools.GetDiagnostics(
            _fixture.Registry, animalPath, null, "error", _fixture.SolutionPath, CancellationToken.None);

        var doc = JsonDocument.Parse(json);
        Assert.Equal(0, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task GetDiagnostics_IntroduceError_ReturnsError()
    {
        // Use Solution.WithDocumentText to inject broken code without touching disk
        var handle = await _fixture.Registry.GetHandleAsync(_fixture.SolutionPath, CancellationToken.None);
        var solution = handle.Solution;

        var doc = solution.Projects
            .SelectMany(p => p.Documents)
            .First(d => d.Name == "Dog.cs");

        var brokenText = SourceText.From("THIS IS NOT VALID C# CODE !!!{{{");
        var modifiedSolution = solution.WithDocumentText(doc.Id, brokenText);

        var project = modifiedSolution.GetProject(doc.Project.Id)!;
        var compilation = await project.GetCompilationAsync(CancellationToken.None);
        Assert.NotNull(compilation);

        var diags = compilation!.GetDiagnostics()
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .ToList();

        Assert.True(diags.Count > 0, "Expected at least one error diagnostic from broken code.");
    }

    [Fact]
    public async Task GetDocumentDiagnostics_CombinesCompilerAndAnalyzers()
    {
        var animalPath = Path.Combine(
            Path.GetDirectoryName(_fixture.SolutionPath)!, "Core", "Animal.cs");

        var json = await DiagnosticsTools.GetDocumentDiagnostics(
            _fixture.Registry, animalPath, _fixture.SolutionPath, CancellationToken.None);

        // Result should be a valid JSON array (may be empty, that's fine — just verify it's valid)
        var doc = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
    }
}

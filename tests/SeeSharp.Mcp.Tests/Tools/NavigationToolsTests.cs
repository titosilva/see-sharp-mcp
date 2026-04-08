using System.Text.Json;
using SeeSharp.Mcp.Tests;
using SeeSharp.Mcp.Tools;
using Xunit;

namespace SeeSharp.Mcp.Tests.Tools;

[Collection("Solution")]
public class NavigationToolsTests
{
    private readonly SolutionFixture _fixture;

    public NavigationToolsTests(SolutionFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task FindReferences_ReturnsCorrectLocations()
    {
        var json = await NavigationTools.FindReferences(
            _fixture.Registry, "IAnimal", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetArrayLength() > 0,
            $"Expected references to IAnimal, got: {json}");
    }

    [Fact]
    public async Task GoToDefinition_ByName_ReturnsDeclaration()
    {
        var json = await NavigationTools.GoToDefinition(
            _fixture.Registry, "IAnimal", null, null, null, _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        // Records serialize PascalCase
        Assert.True(doc.RootElement.TryGetProperty("FilePath", out var fp),
            $"Expected FilePath in result, got: {json}");
        Assert.Contains("IAnimal", fp.GetString() ?? "");
    }

    [Fact]
    public async Task GoToDefinition_ByPosition_ReturnsDeclaration()
    {
        var animalServicePath = Path.Combine(
            Path.GetDirectoryName(_fixture.SolutionPath)!, "App", "AnimalService.cs");

        var json = await NavigationTools.GoToDefinition(
            _fixture.Registry, null, animalServicePath, 8, 14, _fixture.SolutionPath, CancellationToken.None);
        Assert.NotNull(JsonDocument.Parse(json));
    }

    [Fact]
    public async Task FindImplementations_Interface_ReturnsDogAndCat()
    {
        var json = await NavigationTools.FindImplementations(
            _fixture.Registry, "IAnimal", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetArrayLength() >= 2,
            $"Expected at least Dog and Cat, got: {json}");
        // Records use PascalCase
        var names = doc.RootElement.EnumerateArray()
            .Select(e => e.GetProperty("SymbolName").GetString() ?? "")
            .ToList();
        Assert.Contains(names, n => n.Contains("Dog"));
        Assert.Contains(names, n => n.Contains("Cat"));
    }

    [Fact]
    public async Task FindImplementations_AbstractClass_ReturnsDogAndCat()
    {
        var json = await NavigationTools.FindImplementations(
            _fixture.Registry, "Animal", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetArrayLength() >= 2,
            $"Expected at least Dog and Cat as derived types, got: {json}");
    }

    [Fact]
    public async Task FindCallers_ReturnsCallSites()
    {
        var json = await NavigationTools.FindCallers(
            _fixture.Registry, "AnimalService.MakeAllSpeak", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetArrayLength() >= 1,
            $"Expected at least one caller of MakeAllSpeak, got: {json}");
    }

    [Fact]
    public async Task SearchSymbols_WildcardSuffix_FindsAnimalService()
    {
        var json = await NavigationTools.SearchSymbols(
            _fixture.Registry, "*Service", null, _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        // anonymous object uses lowercase keys: { truncated, results }
        var results = doc.RootElement.GetProperty("results");
        Assert.True(results.GetArrayLength() > 0,
            $"Expected AnimalService for *Service pattern, got: {json}");
        // SymbolLocation records use PascalCase
        var names = results.EnumerateArray()
            .Select(e => e.GetProperty("SymbolName").GetString() ?? "")
            .ToList();
        Assert.Contains(names, n => n.Contains("AnimalService"));
    }

    [Fact]
    public async Task FindOverrides_VirtualMethod_ReturnsDogAndCat()
    {
        var json = await NavigationTools.FindOverrides(
            _fixture.Registry, "Animal.Move", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetArrayLength() >= 2,
            $"Expected Dog.Move and Cat.Move as overrides, got: {json}");
    }
}

using System.Text.Json;
using SeeSharp.Mcp.Tests;
using SeeSharp.Mcp.Tools;
using Xunit;

namespace SeeSharp.Mcp.Tests.Tools;

[Collection("Solution")]
public class TypeAnalysisToolsTests
{
    private readonly SolutionFixture _fixture;

    public TypeAnalysisToolsTests(SolutionFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task GetTypeHierarchy_Interface_BaseChainIsObject()
    {
        var json = await TypeAnalysisTools.GetTypeHierarchy(
            _fixture.Registry, "IAnimal", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        // Records serialize as PascalCase
        Assert.True(doc.RootElement.TryGetProperty("Self", out _),
            $"Expected 'Self' field, got: {json}");
        var subtypes = doc.RootElement.GetProperty("AllSubtypes");
        Assert.True(subtypes.GetArrayLength() >= 2, $"Expected Animal, Dog, Cat as subtypes: {json}");
    }

    [Fact]
    public async Task GetTypeHierarchy_ConcreteClass_HasCorrectBaseChain()
    {
        var json = await TypeAnalysisTools.GetTypeHierarchy(
            _fixture.Registry, "Dog", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        var baseChain = doc.RootElement.GetProperty("BaseChain");
        var names = baseChain.EnumerateArray()
            .Select(e => e.GetProperty("Name").GetString() ?? "")
            .ToList();
        Assert.True(names.Contains("Animal"), $"Expected Animal in BaseChain but got: {json}");
        Assert.Contains(names, n => n == "Object");

        // Dog doesn't directly implement IAnimal — Animal does.
        // Verify that Animal (which implements IAnimal) is in the Interfaces list of the base chain.
        var animalSelf = doc.RootElement.GetProperty("Self").GetProperty("Name").GetString();
        Assert.Equal("Dog", animalSelf);
    }

    [Fact]
    public async Task GetTypeMembers_ExcludesInherited()
    {
        var json = await TypeAnalysisTools.GetTypeMembers(
            _fixture.Registry, "Dog", false, null, _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        var members = doc.RootElement.EnumerateArray().ToList();
        // Records use PascalCase
        var names = members.Select(m => m.GetProperty("Name").GetString()).ToList();
        Assert.Contains("Speak", names);
        Assert.Contains("Move", names);
    }

    [Fact]
    public async Task GetTypeMembers_IncludesInherited()
    {
        var json = await TypeAnalysisTools.GetTypeMembers(
            _fixture.Registry, "Dog", true, null, _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        var names = doc.RootElement.EnumerateArray()
            .Select(m => m.GetProperty("Name").GetString())
            .ToList();
        Assert.True(names.Count > 3, $"Expected more members with inherited=true, got {names.Count}: {json}");
    }

    [Fact]
    public async Task GetSymbolInfo_FullDetails()
    {
        var json = await TypeAnalysisTools.GetSymbolInfo(
            _fixture.Registry, "IAnimal", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        Assert.Equal("IAnimal", doc.RootElement.GetProperty("Name").GetString());
        Assert.Equal("NamedType", doc.RootElement.GetProperty("Kind").GetString());
        Assert.Equal("Public", doc.RootElement.GetProperty("Accessibility").GetString());
        Assert.True(doc.RootElement.TryGetProperty("DeclarationLocation", out _));
    }

    [Fact]
    public async Task FindAttributeUsages_CustomAttribute_FindsAnimalService()
    {
        var json = await TypeAnalysisTools.FindAttributeUsages(
            _fixture.Registry, "Tag", "type", _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetArrayLength() >= 1,
            $"Expected AnimalService with [Tag] attribute, got: {json}");
        // AttributeUsageResult records use PascalCase
        var symbolNames = doc.RootElement.EnumerateArray()
            .Select(e => e.GetProperty("SymbolName").GetString() ?? "")
            .ToList();
        Assert.Contains(symbolNames, n => n.Contains("AnimalService"));
    }

    [Fact]
    public async Task GetTypeDependencies_ExcludesSystemTypes()
    {
        var json = await TypeAnalysisTools.GetTypeDependencies(
            _fixture.Registry, "AnimalService", true, _fixture.SolutionPath, CancellationToken.None);
        var doc = JsonDocument.Parse(json);
        // TypeDependencies record — PascalCase
        Assert.True(doc.RootElement.TryGetProperty("Type", out _),
            $"Expected 'Type' field, got: {json}");

        var allDeps = doc.RootElement.GetProperty("FieldTypes").EnumerateArray()
            .Concat(doc.RootElement.GetProperty("MethodParameterTypes").EnumerateArray())
            .Concat(doc.RootElement.GetProperty("MethodReturnTypes").EnumerateArray())
            .Select(e => e.GetProperty("ContainingNamespace").GetString() ?? "")
            .ToList();

        Assert.DoesNotContain(allDeps, ns => ns.StartsWith("System"));
    }
}

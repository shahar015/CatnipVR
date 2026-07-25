using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

public class ManifestValidatorTests
{
    private static CatmodManifest Valid() => new CatmodManifest
    {
        Id = "example-module",
        Name = "Example Module",
        Version = "1.2.3",
        Author = "someone",
        GameVersions = new List<string> { "1.9.24" },
        ManualUrl = "https://ktane.timwi.de/HTML/Example%20Module.html",
    };

    [Fact]
    public void ValidManifestHasNoErrors()
    {
        Assert.Empty(ManifestValidator.Validate(Valid()));
    }

    [Fact]
    public void RejectsNullManifest()
    {
        var errors = ManifestValidator.Validate(null);
        Assert.Equal("manifest: missing or unparseable", Assert.Single(errors));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Has Spaces")]
    [InlineData("UPPERCASE")]
    [InlineData("-starts-with-dash")]
    [InlineData("a")] // too short: needs 2+ chars
    public void RejectsBadIds(string? id)
    {
        var m = Valid();
        m.Id = id;
        Assert.Contains(ManifestValidator.Validate(m), e => e.StartsWith("id:"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.2")]
    [InlineData("v1.2.3")]
    [InlineData("1.2.3-beta")]
    public void RejectsBadVersions(string? version)
    {
        var m = Valid();
        m.Version = version;
        Assert.Contains(ManifestValidator.Validate(m), e => e.StartsWith("version:"));
    }

    [Fact]
    public void RejectsBlankAuthor()
    {
        var m = Valid();
        m.Author = " ";
        Assert.Contains(ManifestValidator.Validate(m), e => e.StartsWith("author:"));
    }

    [Fact]
    public void RejectsNeedyModuleTypeInV1()
    {
        var m = Valid();
        m.ModuleType = "needy";
        Assert.Contains(ManifestValidator.Validate(m), e => e.StartsWith("moduleType:"));
    }

    [Fact]
    public void RejectsEmptyGameVersions()
    {
        var m = Valid();
        m.GameVersions = new List<string>();
        Assert.Contains(ManifestValidator.Validate(m), e => e.StartsWith("gameVersions:"));
    }

    [Fact]
    public void RejectsBlankGameVersionEntry()
    {
        var m = Valid();
        m.GameVersions = new List<string> { "1.9.24", " " };
        Assert.Contains(ManifestValidator.Validate(m), e => e == "gameVersions: entries must be non-empty");
    }

    [Fact]
    public void RejectsNonHttpManualUrl()
    {
        var m = Valid();
        m.ManualUrl = "ftp://example.com/manual";
        Assert.Contains(ManifestValidator.Validate(m), e => e.StartsWith("manualUrl:"));
    }

    [Fact]
    public void RejectsBadDependencyIds()
    {
        var m = Valid();
        m.Dependencies = new List<string> { "Bad Dep!" };
        Assert.Contains(ManifestValidator.Validate(m), e => e.StartsWith("dependencies:"));
    }

    [Fact]
    public void ReportsNullDependencyDistinctlyFromEmptyString()
    {
        var m = Valid();
        m.Dependencies = new List<string> { null!, "" };
        var errors = ManifestValidator.Validate(m);
        Assert.Contains(errors, e => e == "dependencies: entry must not be null");
        Assert.Contains(errors, e => e == "dependencies: \"\" is not a valid mod id");
    }

    [Fact]
    public void MissingNameAndWrongSchemaVersionAreReported()
    {
        var m = Valid();
        m.Name = " ";
        m.SchemaVersion = 2;
        var errors = ManifestValidator.Validate(m);
        Assert.Contains(errors, e => e.StartsWith("name:"));
        Assert.Contains(errors, e => e.StartsWith("schemaVersion:"));
    }
}

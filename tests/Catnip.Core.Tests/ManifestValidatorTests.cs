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
        Assert.Contains(ManifestValidator.Validate(m), e => e.Contains("id"));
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
        Assert.Contains(ManifestValidator.Validate(m), e => e.Contains("version"));
    }

    [Fact]
    public void RejectsNeedyModuleTypeInV1()
    {
        var m = Valid();
        m.ModuleType = "needy";
        Assert.Contains(ManifestValidator.Validate(m), e => e.Contains("moduleType"));
    }

    [Fact]
    public void RejectsEmptyGameVersions()
    {
        var m = Valid();
        m.GameVersions = new List<string>();
        Assert.Contains(ManifestValidator.Validate(m), e => e.Contains("gameVersions"));
    }

    [Fact]
    public void RejectsNonHttpManualUrl()
    {
        var m = Valid();
        m.ManualUrl = "ftp://example.com/manual";
        Assert.Contains(ManifestValidator.Validate(m), e => e.Contains("manualUrl"));
    }

    [Fact]
    public void RejectsBadDependencyIds()
    {
        var m = Valid();
        m.Dependencies = new List<string> { "Bad Dep!" };
        Assert.Contains(ManifestValidator.Validate(m), e => e.Contains("dependencies"));
    }

    [Fact]
    public void MissingNameAndWrongSchemaVersionAreReported()
    {
        var m = Valid();
        m.Name = " ";
        m.SchemaVersion = 2;
        var errors = ManifestValidator.Validate(m);
        Assert.Contains(errors, e => e.Contains("name"));
        Assert.Contains(errors, e => e.Contains("schemaVersion"));
    }
}

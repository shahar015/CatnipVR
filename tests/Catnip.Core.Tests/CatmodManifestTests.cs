using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

public class CatmodManifestTests
{
    private static CatmodManifest Sample() => new CatmodManifest
    {
        Id = "example-module",
        Name = "Example Module",
        Version = "1.2.3",
        Author = "someone",
        GameVersions = new List<string> { "1.9.24" },
        Dependencies = new List<string> { "other-mod" },
        ManualUrl = "https://ktane.timwi.de/HTML/Example%20Module.html",
    };

    [Fact]
    public void RoundTripsThroughJson()
    {
        var json = CatnipJson.Serialize(Sample());
        var back = CatnipJson.Deserialize<CatmodManifest>(json);
        Assert.Equal("example-module", back.Id);
        Assert.Equal("Example Module", back.Name);
        Assert.Equal("1.2.3", back.Version);
        Assert.Equal("regular", back.ModuleType);
        Assert.Equal(1, back.SchemaVersion);
        Assert.Equal(new[] { "1.9.24" }, back.GameVersions);
        Assert.Equal(new[] { "other-mod" }, back.Dependencies);
    }

    [Fact]
    public void UsesCamelCasePropertyNames()
    {
        var json = CatnipJson.Serialize(Sample());
        Assert.Contains("\"gameVersions\"", json);
        Assert.Contains("\"manualUrl\"", json);
        Assert.DoesNotContain("\"GameVersions\"", json);
    }
}

using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

public class RepoIndexBuilderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("catnip-repo-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string MakeCatmod(string id)
    {
        var src = Path.Combine(_dir, "src-" + id);
        Directory.CreateDirectory(src);
        var manifest = new CatmodManifest
        {
            Id = id,
            Name = "Module " + id,
            Version = "1.0.0",
            Author = "someone",
            GameVersions = new List<string> { "1.9.24" },
        };
        File.WriteAllText(Path.Combine(src, "manifest.json"), CatnipJson.Serialize(manifest));
        File.WriteAllText(Path.Combine(src, "sidecar.json"), CatnipJson.Serialize(new SidecarManifest()));
        File.WriteAllBytes(Path.Combine(src, "module.bundle"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(src, "Module.dll"), new byte[] { 2 });
        var outPath = Path.Combine(_dir, id + ".catmod");
        CatmodPackage.Pack(src, outPath);
        return outPath;
    }

    [Fact]
    public void BuildsSortedIndexWithDownloadUrls()
    {
        var paths = new List<string> { MakeCatmod("zulu-mod"), MakeCatmod("alpha-mod") };
        var index = RepoIndexBuilder.Build(paths, "https://example.github.io/repo/", "2026-07-25T00:00:00Z");

        Assert.Equal(1, index.SchemaVersion);
        Assert.Equal("2026-07-25T00:00:00Z", index.GeneratedAtUtc);
        Assert.Equal(2, index.Mods.Count);
        Assert.Equal("alpha-mod", index.Mods[0].Id);
        Assert.Equal("zulu-mod", index.Mods[1].Id);
        Assert.Equal("https://example.github.io/repo/alpha-mod.catmod", index.Mods[0].DownloadUrl);
        Assert.Matches("^[0-9a-f]{64}$", index.Mods[0].Sha256);
        Assert.True(index.Mods[0].FileSizeBytes > 0);
        Assert.Equal("regular", index.Mods[0].ModuleType);
    }

    [Fact]
    public void RejectsDuplicateIds()
    {
        var a = MakeCatmod("same-mod");
        var b = Path.Combine(_dir, "copy.catmod");
        File.Copy(a, b);
        var ex = Assert.Throws<InvalidOperationException>(
            () => RepoIndexBuilder.Build(new List<string> { a, b }, "https://x.example", "2026-07-25T00:00:00Z"));
        Assert.Contains("same-mod", ex.Message);
    }

    [Fact]
    public void RejectsInvalidPackage()
    {
        var bad = Path.Combine(_dir, "bad.catmod");
        File.WriteAllBytes(bad, new byte[] { 1, 2 });
        var ex = Assert.Throws<InvalidOperationException>(
            () => RepoIndexBuilder.Build(new List<string> { bad }, "https://x.example", "2026-07-25T00:00:00Z"));
        Assert.Contains("bad.catmod", ex.Message);
    }
}

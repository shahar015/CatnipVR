using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

public class RepoIndexBuilderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("catnip-repo-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string MakeCatmod(string id) => MakeCatmod(id, Path.Combine(_dir, id + ".catmod"));

    private string MakeCatmod(string id, string outPath)
    {
        var src = Path.Combine(_dir, "src-" + id);
        Directory.CreateDirectory(src);
        // Every field gets a value distinct from every other field's, and tied to the mod id, so a
        // transposition in the manifest-to-entry copy (Name = Author, or entry[0] taking entry[1]'s
        // value) fails an assertion instead of shipping green.
        var manifest = new CatmodManifest
        {
            Id = id,
            Name = "Name of " + id,
            Version = "1.2.3",
            Author = "Author of " + id,
            GameVersions = new List<string> { "1.9.24", "1.9.25" },
            ManualUrl = "https://manual.example/" + id,
        };
        File.WriteAllText(Path.Combine(src, "manifest.json"), CatnipJson.Serialize(manifest));
        File.WriteAllText(Path.Combine(src, "sidecar.json"), CatnipJson.Serialize(new SidecarManifest()));
        File.WriteAllBytes(Path.Combine(src, "module.bundle"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(src, "Module.dll"), new byte[] { 2 });
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        CatmodPackage.Pack(src, outPath);
        return outPath;
    }

    [Fact]
    public void BuildsSortedIndexWithDownloadUrls()
    {
        var zulu = MakeCatmod("zulu-mod");
        var alpha = MakeCatmod("alpha-mod");
        var paths = new List<string> { zulu, alpha };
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

        // All ten mapped fields, since Build is almost entirely field copying: an unasserted
        // field is a transposition that ships green.
        var entry = index.Mods[0];
        Assert.Equal("Name of alpha-mod", entry.Name);
        Assert.Equal("1.2.3", entry.Version);
        Assert.Equal("Author of alpha-mod", entry.Author);
        Assert.Equal(new[] { "1.9.24", "1.9.25" }, entry.GameVersions);
        Assert.Equal("https://manual.example/alpha-mod", entry.ManualUrl);
        Assert.Equal(new FileInfo(alpha).Length, entry.FileSizeBytes);

        // Per-mod values must not bleed across entries.
        Assert.Equal("Name of zulu-mod", index.Mods[1].Name);
        Assert.Equal("Author of zulu-mod", index.Mods[1].Author);
        Assert.Equal("https://example.github.io/repo/zulu-mod.catmod", index.Mods[1].DownloadUrl);
        Assert.Equal(new FileInfo(zulu).Length, index.Mods[1].FileSizeBytes);
        Assert.NotEqual(entry.Sha256, index.Mods[1].Sha256);
    }

    [Fact]
    public void RejectsNullArguments()
    {
        var path = MakeCatmod("alpha-mod");
        var paths = new List<string> { path };

        var byPaths = Assert.Throws<ArgumentNullException>(
            () => RepoIndexBuilder.Build(null!, "https://x.example", "2026-07-25T00:00:00Z"));
        Assert.Equal("catmodFilePaths", byPaths.ParamName);

        var byBase = Assert.Throws<ArgumentNullException>(
            () => RepoIndexBuilder.Build(paths, null!, "2026-07-25T00:00:00Z"));
        Assert.Equal("baseUrl", byBase.ParamName);
    }

    /// <summary>A blank base yields root-relative download URLs, which the browser installer resolves against the wrong origin.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData("///")]
    public void RejectsBlankBaseUrl(string baseUrl)
    {
        var paths = new List<string> { MakeCatmod("alpha-mod") };
        var ex = Assert.Throws<ArgumentException>(
            () => RepoIndexBuilder.Build(paths, baseUrl, "2026-07-25T00:00:00Z"));
        Assert.Equal("baseUrl", ex.ParamName);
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

    /// <summary>
    /// Distinct ids are not enough: downloadUrl is built from the file's base name, so two mods
    /// packaged under the same name in different directories would publish one URL for two
    /// entries and fail sha256 verification on a headset.
    /// </summary>
    [Fact]
    public void RejectsCollidingFileNames()
    {
        var a = MakeCatmod("alpha-mod", Path.Combine(_dir, "out-a", "module.catmod"));
        var b = MakeCatmod("zulu-mod", Path.Combine(_dir, "out-b", "module.catmod"));
        var ex = Assert.Throws<InvalidOperationException>(
            () => RepoIndexBuilder.Build(new List<string> { a, b }, "https://x.example", "2026-07-25T00:00:00Z"));
        Assert.Contains("module.catmod", ex.Message);
        Assert.Contains("alpha-mod", ex.Message);
        Assert.Contains("zulu-mod", ex.Message);
    }

    /// <summary>Case-only differences collide too: these become URL path segments and land on case-insensitive filesystems.</summary>
    [Fact]
    public void RejectsFileNamesDifferingOnlyByCase()
    {
        var a = MakeCatmod("alpha-mod", Path.Combine(_dir, "out-a", "module.catmod"));
        var b = MakeCatmod("zulu-mod", Path.Combine(_dir, "out-b", "Module.catmod"));
        var ex = Assert.Throws<InvalidOperationException>(
            () => RepoIndexBuilder.Build(new List<string> { a, b }, "https://x.example", "2026-07-25T00:00:00Z"));
        Assert.Contains("Module.catmod", ex.Message);
        Assert.Contains("module.catmod", ex.Message);
    }

    [Fact]
    public void EscapesFileNameInDownloadUrl()
    {
        var path = MakeCatmod("spacey-mod", Path.Combine(_dir, "spacey mod.catmod"));
        var index = RepoIndexBuilder.Build(
            new List<string> { path }, "https://example.github.io/repo/", "2026-07-25T00:00:00Z");

        Assert.Equal("https://example.github.io/repo/spacey%20mod.catmod", index.Mods[0].DownloadUrl);
        Assert.True(Uri.TryCreate(index.Mods[0].DownloadUrl, UriKind.Absolute, out var uri));
        Assert.Equal("/repo/spacey%20mod.catmod", uri!.AbsolutePath);
    }

    [Fact]
    public void RejectsInvalidPackage()
    {
        var bad = Path.Combine(_dir, "bad.catmod");
        File.WriteAllBytes(bad, new byte[] { 1, 2 });
        var ex = Assert.Throws<InvalidOperationException>(
            () => RepoIndexBuilder.Build(new List<string> { bad }, "https://x.example", "2026-07-25T00:00:00Z"));
        Assert.Contains("bad.catmod", ex.Message);
        // The structured error list must survive the rethrow for debugging, not just its flattened text.
        var inner = Assert.IsType<CatmodFormatException>(ex.InnerException);
        Assert.NotEmpty(inner.Errors);
    }
}

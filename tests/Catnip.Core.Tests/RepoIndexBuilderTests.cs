using Catnip.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Catnip.Core.Tests;

public class RepoIndexBuilderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("catnip-repo-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string MakeCatmod(string id, bool withCover = false)
        => MakeCatmod(id, Path.Combine(_dir, id + ".catmod"), withCover);

    private string MakeCatmod(string id, string outPath, bool withCover = false)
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
            Dependencies = new List<string> { "dep-one-of-" + id, "dep-two-of-" + id },
            ManualUrl = "https://manual.example/" + id,
        };
        File.WriteAllText(Path.Combine(src, "manifest.json"), CatnipJson.Serialize(manifest));
        File.WriteAllText(Path.Combine(src, "sidecar.json"), CatnipJson.Serialize(new SidecarManifest()));
        File.WriteAllBytes(Path.Combine(src, "module.bundle"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(src, "Module.dll"), new byte[] { 2 });
        var coverPath = Path.Combine(src, "cover.png");
        if (withCover) File.WriteAllBytes(coverPath, new byte[] { 3 });
        else if (File.Exists(coverPath)) File.Delete(coverPath);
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

        // All twelve mapped fields, since Build is almost entirely field copying: an unasserted
        // field is a transposition that ships green.
        var entry = index.Mods[0];
        Assert.Equal("Name of alpha-mod", entry.Name);
        Assert.Equal("1.2.3", entry.Version);
        Assert.Equal("Author of alpha-mod", entry.Author);
        Assert.Equal(new[] { "1.9.24", "1.9.25" }, entry.GameVersions);
        Assert.Equal(new[] { "dep-one-of-alpha-mod", "dep-two-of-alpha-mod" }, entry.Dependencies);
        Assert.Equal("https://manual.example/alpha-mod", entry.ManualUrl);
        Assert.Equal(new FileInfo(alpha).Length, entry.FileSizeBytes);
        Assert.False(entry.HasCover);

        // Per-mod values must not bleed across entries.
        Assert.Equal("Name of zulu-mod", index.Mods[1].Name);
        Assert.Equal("Author of zulu-mod", index.Mods[1].Author);
        Assert.Equal(new[] { "dep-one-of-zulu-mod", "dep-two-of-zulu-mod" }, index.Mods[1].Dependencies);
        Assert.Equal("https://example.github.io/repo/zulu-mod.catmod", index.Mods[1].DownloadUrl);
        Assert.Equal(new FileInfo(zulu).Length, index.Mods[1].FileSizeBytes);
        Assert.NotEqual(entry.Sha256, index.Mods[1].Sha256);
    }

    /// <summary>
    /// The browser installer cannot resolve or even display a dependency chain if the index does
    /// not carry it -- without this it would have to download every .catmod to read the manifests.
    /// Same for the cover: a mod list needs to know a thumbnail exists before it downloads one.
    /// </summary>
    [Fact]
    public void CarriesDependenciesAndCoverSignalIntoTheIndex()
    {
        var withCover = MakeCatmod("alpha-mod", withCover: true);
        var withoutCover = MakeCatmod("zulu-mod", withCover: false);
        var index = RepoIndexBuilder.Build(
            new List<string> { withCover, withoutCover }, "https://x.example", "2026-07-25T00:00:00Z");

        Assert.True(index.Mods[0].HasCover);
        Assert.False(index.Mods[1].HasCover);
        Assert.Equal(new[] { "dep-one-of-alpha-mod", "dep-two-of-alpha-mod" }, index.Mods[0].Dependencies);
        Assert.Equal(new[] { "dep-one-of-zulu-mod", "dep-two-of-zulu-mod" }, index.Mods[1].Dependencies);

        // Both must survive the serialized document the installer actually fetches, not just the
        // in-memory object: NullValueHandling.Ignore would silently drop a null dependencies list.
        var json = JObject.Parse(CatnipJson.Serialize(index));
        Assert.Equal(new[] { "dep-one-of-alpha-mod", "dep-two-of-alpha-mod" },
            json["mods"]![0]!["dependencies"]!.Select(t => t.Value<string>()));
        Assert.True(json["mods"]![0]!["hasCover"]!.Value<bool>());
        Assert.False(json["mods"]![1]!["hasCover"]!.Value<bool>());
    }

    /// <summary>
    /// A manifest may legally omit dependencies. The key must still be present in the index, as an
    /// empty array -- an installer should not have to distinguish "no dependencies" from "missing".
    /// </summary>
    [Fact]
    public void MissingDependenciesBecomeAnEmptyArrayNotAMissingKey()
    {
        var src = Path.Combine(_dir, "src-nodeps");
        Directory.CreateDirectory(src);
        var manifest = new CatmodManifest
        {
            Id = "nodeps-mod",
            Name = "No Deps",
            Version = "1.0.0",
            Author = "someone",
            GameVersions = new List<string> { "1.9.24" },
            Dependencies = null!,
        };
        File.WriteAllText(Path.Combine(src, "manifest.json"), CatnipJson.Serialize(manifest));
        File.WriteAllText(Path.Combine(src, "sidecar.json"), CatnipJson.Serialize(new SidecarManifest()));
        File.WriteAllBytes(Path.Combine(src, "module.bundle"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(src, "Module.dll"), new byte[] { 2 });
        var outPath = Path.Combine(_dir, "nodeps-mod.catmod");
        CatmodPackage.Pack(src, outPath);

        var index = RepoIndexBuilder.Build(
            new List<string> { outPath }, "https://x.example", "2026-07-25T00:00:00Z");

        Assert.Empty(index.Mods[0].Dependencies);
        var deps = JObject.Parse(CatnipJson.Serialize(index))["mods"]![0]!["dependencies"];
        Assert.NotNull(deps);
        Assert.Equal(JTokenType.Array, deps!.Type);
        Assert.Empty(deps);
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

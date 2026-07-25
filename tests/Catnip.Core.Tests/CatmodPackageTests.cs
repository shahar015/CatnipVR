using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

public class CatmodPackageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("catnip-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string MakeSourceDir(bool withCover = true, bool withDll = true)
    {
        var src = Path.Combine(_dir, "src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(src);
        var manifest = new CatmodManifest
        {
            Id = "example-module",
            Name = "Example Module",
            Version = "1.0.0",
            Author = "someone",
            GameVersions = new List<string> { "1.9.24" },
        };
        File.WriteAllText(Path.Combine(src, "manifest.json"), CatnipJson.Serialize(manifest));
        File.WriteAllText(Path.Combine(src, "sidecar.json"), CatnipJson.Serialize(new SidecarManifest()));
        File.WriteAllBytes(Path.Combine(src, "module.bundle"), new byte[] { 1, 2, 3 });
        if (withDll) File.WriteAllBytes(Path.Combine(src, "Module.dll"), new byte[] { 4, 5 });
        if (withCover) File.WriteAllBytes(Path.Combine(src, "cover.png"), new byte[] { 6 });
        return src;
    }

    [Fact]
    public void PackThenReadRoundTrips()
    {
        var outPath = Path.Combine(_dir, "example.catmod");
        var manifest = CatmodPackage.Pack(MakeSourceDir(), outPath);
        Assert.Equal("example-module", manifest.Id);

        var pkg = CatmodPackage.Read(outPath);
        Assert.Equal("example-module", pkg.Manifest.Id);
        Assert.Equal(1, pkg.Sidecar.SchemaVersion);
        Assert.True(pkg.HasCover);
        Assert.Equal(new FileInfo(outPath).Length, pkg.FileSizeBytes);
        Assert.Matches("^[0-9a-f]{64}$", pkg.Sha256Hex);
        Assert.Empty(CatmodPackage.Validate(outPath));
    }

    [Fact]
    public void CoverIsOptional()
    {
        var outPath = Path.Combine(_dir, "nocover.catmod");
        CatmodPackage.Pack(MakeSourceDir(withCover: false), outPath);
        var pkg = CatmodPackage.Read(outPath);
        Assert.False(pkg.HasCover);
    }

    [Fact]
    public void PackRejectsMissingRequiredFile()
    {
        var outPath = Path.Combine(_dir, "bad.catmod");
        var ex = Assert.Throws<CatmodFormatException>(
            () => CatmodPackage.Pack(MakeSourceDir(withDll: false), outPath));
        Assert.Contains(ex.Errors, e => e.Contains("Module.dll"));
        Assert.False(File.Exists(outPath));
    }

    [Fact]
    public void PackRejectsInvalidManifest()
    {
        var src = MakeSourceDir();
        File.WriteAllText(Path.Combine(src, "manifest.json"),
            CatnipJson.Serialize(new CatmodManifest { Id = "BAD ID" }));
        var ex = Assert.Throws<CatmodFormatException>(
            () => CatmodPackage.Pack(src, Path.Combine(_dir, "bad2.catmod")));
        Assert.Contains(ex.Errors, e => e.Contains("id"));
    }

    [Fact]
    public void ValidateReportsErrorsOnGarbageZip()
    {
        var path = Path.Combine(_dir, "garbage.catmod");
        File.WriteAllBytes(path, new byte[] { 0x50, 0x4B, 0x99, 0x99 });
        Assert.NotEmpty(CatmodPackage.Validate(path));
    }

    [Fact]
    public void ReadThrowsOnInvalidPackage()
    {
        var path = Path.Combine(_dir, "garbage2.catmod");
        File.WriteAllBytes(path, new byte[] { 1 });
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }
}

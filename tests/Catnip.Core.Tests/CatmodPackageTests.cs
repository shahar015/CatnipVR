using System.IO.Compression;
using System.Text;
using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

/// <summary>
/// xUnit v2 has no runtime skip (no Assert.Skip), so a FactAttribute subclass that sets Skip in
/// its constructor is the package-free way to express "this cannot run here". Reporting Skipped
/// keeps the lost coverage visible, unlike an early return that reports a green Pass.
/// </summary>
public sealed class WindowsOnlyFactAttribute : FactAttribute
{
    public WindowsOnlyFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Requires Windows: FileShare.None locking is advisory-only on Unix.";
    }
}

public class CatmodPackageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("catnip-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static CatmodManifest ValidManifest() => new CatmodManifest
    {
        Id = "example-module",
        Name = "Example Module",
        Version = "1.0.0",
        Author = "someone",
        GameVersions = new List<string> { "1.9.24" },
    };

    private string MakeSourceDir(bool withCover = true, bool withDll = true)
    {
        var src = Path.Combine(_dir, "src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(src);
        var manifest = ValidManifest();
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
        Assert.Contains(ex.Errors, e => e.StartsWith("id:"));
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

    /// <summary>
    /// Builds a .catmod by hand so the read path can be probed with entry payloads that
    /// Pack would never emit.
    /// </summary>
    private string BuildZip(string name, string manifestJson, string sidecarJson)
    {
        var path = Path.Combine(_dir, name);
        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            AddEntry(zip, CatmodPackage.EntryManifest, manifestJson);
            AddEntry(zip, CatmodPackage.EntrySidecar, sidecarJson);
            AddEntry(zip, CatmodPackage.EntryBundle, "bundle");
            AddEntry(zip, CatmodPackage.EntryDll, "dll");
        }
        return path;
    }

    private static void AddEntry(ZipArchive zip, string entryName, string content)
    {
        using (var writer = new StreamWriter(zip.CreateEntry(entryName).Open()))
            writer.Write(content);
    }

    [Fact]
    public void PackRejectsNullLiteralManifest()
    {
        var src = MakeSourceDir();
        File.WriteAllText(Path.Combine(src, CatmodPackage.EntryManifest), "null");
        var outPath = Path.Combine(_dir, "nullmanifest.catmod");

        var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(src, outPath));
        Assert.Contains(ex.Errors, e => e.Contains("manifest.json:"));
        Assert.False(File.Exists(outPath));
    }

    [Fact]
    public void PackReportsMalformedManifestAsUnparseableNotEmpty()
    {
        var src = MakeSourceDir();
        File.WriteAllText(Path.Combine(src, CatmodPackage.EntryManifest), "{ not json");

        var ex = Assert.Throws<CatmodFormatException>(
            () => CatmodPackage.Pack(src, Path.Combine(_dir, "malformed.catmod")));
        Assert.Contains(ex.Errors, e => e.Contains("manifest.json: unparseable"));
        Assert.DoesNotContain(ex.Errors, e => e.Contains("manifest.json: empty"));
    }

    [Fact]
    public void ReadRejectsNullLiteralManifestEntry()
    {
        var path = BuildZip("nullmanifest-read.catmod", "null", CatnipJson.Serialize(new SidecarManifest()));

        var errors = CatmodPackage.Validate(path);
        Assert.Contains(errors, e => e.Contains("manifest.json:"));
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    [Fact]
    public void ReadRejectsNullLiteralSidecarEntry()
    {
        var path = BuildZip("nullsidecar-read.catmod", CatnipJson.Serialize(ValidManifest()), "null");

        var errors = CatmodPackage.Validate(path);
        Assert.Contains(errors, e => e.Contains("sidecar.json:"));
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    [WindowsOnlyFact]
    public void ValidateReportsErrorOnUnreadableFile()
    {
        var outPath = Path.Combine(_dir, "locked.catmod");
        CatmodPackage.Pack(MakeSourceDir(), outPath);
        Assert.Empty(CatmodPackage.Validate(outPath));

        using (new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var errors = CatmodPackage.Validate(outPath);
            Assert.Contains(errors, e => e.Contains("cannot read file"));
            Assert.DoesNotContain(errors, e => e.Contains("not a valid zip archive"));
            Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(outPath));
        }
    }

    // ---- Pack write-phase failures leave no output behind ----

    [Fact]
    public void PackFailsCleanlyWhenOutputDirectoryMissing()
    {
        var missingDir = Path.Combine(_dir, "does-not-exist");
        var outPath = Path.Combine(missingDir, "out.catmod");

        var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(MakeSourceDir(), outPath));
        Assert.Contains(ex.Errors, e => e.Contains("cannot write package"));
        Assert.False(File.Exists(outPath));
        Assert.False(Directory.Exists(missingDir));
    }

    [WindowsOnlyFact]
    public void PackLeavesNoOutputWhenSourceFileBecomesUnreadable()
    {
        var src = MakeSourceDir();
        var outPath = Path.Combine(_dir, "vanished.catmod");

        // Deterministic stand-in for "a source file became unreadable after the existence check":
        // Module.dll passes File.Exists but cannot be opened by CreateEntryFromFile.
        using (new FileStream(Path.Combine(src, CatmodPackage.EntryDll),
                              FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(src, outPath));
            Assert.Contains(ex.Errors, e => e.Contains("cannot write package"));
        }

        Assert.False(File.Exists(outPath));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp-*"));
    }

    [WindowsOnlyFact]
    public void FailedPackLeavesAnExistingPackageIntact()
    {
        var outPath = Path.Combine(_dir, "existing.catmod");
        CatmodPackage.Pack(MakeSourceDir(), outPath);
        var originalHash = CatmodPackage.Read(outPath).Sha256Hex;

        // Repack over the same destination from a source whose Module.dll cannot be opened.
        var src = MakeSourceDir();
        using (new FileStream(Path.Combine(src, CatmodPackage.EntryDll),
                              FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(src, outPath));
        }

        // A failed repack must not destroy the package that was already there.
        Assert.True(File.Exists(outPath));
        Assert.Empty(CatmodPackage.Validate(outPath));
        Assert.Equal(originalHash, CatmodPackage.Read(outPath).Sha256Hex);
    }

    [Fact]
    public void PackOverwritesExistingOutputFile()
    {
        var outPath = Path.Combine(_dir, "overwrite.catmod");
        File.WriteAllBytes(outPath, new byte[] { 0xFF, 0xFF, 0xFF });

        CatmodPackage.Pack(MakeSourceDir(), outPath);

        Assert.Empty(CatmodPackage.Validate(outPath));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp-*"));
    }

    // ---- Bounded reads of untrusted entries ----

    [Fact]
    public void ReadRejectsOversizedJsonEntry()
    {
        var huge = new string('a', CatmodPackage.MaxJsonEntryBytes + 1024);
        var path = BuildZip("oversize.catmod", "\"" + huge + "\"", CatnipJson.Serialize(new SidecarManifest()));

        var errors = CatmodPackage.Validate(path);
        Assert.Contains(errors, e => e.Contains("manifest.json: too large"));
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    [Fact]
    public void ReadSurvivesJsonEntryThatUnderstatesItsLength()
    {
        var huge = new string('a', CatmodPackage.MaxJsonEntryBytes + 1024);
        var path = BuildZip("liar.catmod", "\"" + huge + "\"", CatnipJson.Serialize(new SidecarManifest()));
        // The central directory now claims 16 bytes while the payload inflates past the cap, so
        // the cheap entry.Length reject is bypassed. Measured behaviour: .NET's ZipArchive stops
        // the entry stream at the *declared* length, so the read is truncated to 16 bytes and
        // surfaces as a parse error rather than a size error. Either way the guarantee that
        // matters holds -- a clean error string, no exception escaping, no unbounded allocation.
        // The byte-counting reader is the backstop for runtimes that do not truncate (Mono/Unity,
        // which this netstandard2.0 assembly also targets); see the report for why it is retained.
        PatchCentralDirectoryUncompressedSize(path, CatmodPackage.EntryManifest, 16);

        var errors = CatmodPackage.Validate(path);
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.StartsWith("manifest.json:"));
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    [Fact]
    public void ValidJsonEntriesUnderTheCapStillLoad()
    {
        var outPath = Path.Combine(_dir, "undercap.catmod");
        CatmodPackage.Pack(MakeSourceDir(), outPath);
        Assert.Equal("example-module", CatmodPackage.Read(outPath).Manifest.Id);
    }

    // ---- Duplicate entries ----

    [Fact]
    public void ReadRejectsDuplicateEntryNames()
    {
        var path = Path.Combine(_dir, "dupes.catmod");
        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            AddEntry(zip, CatmodPackage.EntryManifest, CatnipJson.Serialize(ValidManifest()));
            // Second manifest.json: GetEntry sees the first, an extract-all loop sees this one.
            AddEntry(zip, CatmodPackage.EntryManifest, "{\"id\":\"evil-module\"}");
            AddEntry(zip, CatmodPackage.EntrySidecar, CatnipJson.Serialize(new SidecarManifest()));
            AddEntry(zip, CatmodPackage.EntryBundle, "bundle");
            AddEntry(zip, CatmodPackage.EntryDll, "dll");
        }

        var errors = CatmodPackage.Validate(path);
        Assert.Contains(errors, e => e == "duplicate entry: manifest.json");
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    [Fact]
    public void ReadRejectsEntryNamesDifferingOnlyByCase()
    {
        var path = Path.Combine(_dir, "casecollide.catmod");
        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            AddEntry(zip, CatmodPackage.EntryManifest, CatnipJson.Serialize(ValidManifest()));
            AddEntry(zip, CatmodPackage.EntrySidecar, CatnipJson.Serialize(new SidecarManifest()));
            AddEntry(zip, CatmodPackage.EntryBundle, "bundle");
            AddEntry(zip, CatmodPackage.EntryDll, "dll");
            // Distinct per the zip spec, the same file once extracted on Windows or macOS.
            AddEntry(zip, "module.dll", "impostor");
        }

        var errors = CatmodPackage.Validate(path);
        Assert.Contains(errors, e => e.Contains("differ only by case")
                                     && e.Contains("Module.dll") && e.Contains("module.dll"));
        // The case collision is reported on its own, not as an exact duplicate.
        Assert.DoesNotContain(errors, e => e.StartsWith("duplicate entry:"));
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    [Fact]
    public void PackFailsCleanlyOnMalformedOutputPath()
    {
        // Built by concatenation: Path.Combine's own validation would pre-empt the test.
        var badPath = _dir + Path.DirectorySeparatorChar + "bad\0name.catmod";

        var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(MakeSourceDir(), badPath));
        Assert.Contains(ex.Errors, e => e.Contains("cannot write package"));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp-*"));
    }

    // ---- A thrown CatmodFormatException always carries a reason ----

    [Fact]
    public void ReadNeverThrowsWithAnEmptyErrorList()
    {
        var cases = new List<string>
        {
            BuildZip("reason-nullmanifest.catmod", "null", CatnipJson.Serialize(new SidecarManifest())),
            BuildZip("reason-badmanifest.catmod", "{ not json", CatnipJson.Serialize(new SidecarManifest())),
            BuildZip("reason-invalid.catmod", CatnipJson.Serialize(new CatmodManifest { Id = "BAD ID" }),
                     CatnipJson.Serialize(new SidecarManifest())),
            Path.Combine(_dir, "reason-missing.catmod"),
        };
        var garbage = Path.Combine(_dir, "reason-garbage.catmod");
        File.WriteAllBytes(garbage, new byte[] { 1, 2, 3 });
        cases.Add(garbage);

        foreach (var path in cases)
        {
            var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
            Assert.NotEmpty(ex.Errors);
            Assert.All(ex.Errors, e => Assert.False(string.IsNullOrWhiteSpace(e)));
            Assert.Equal(ex.Errors, CatmodPackage.Validate(path));
        }
    }

    /// <summary>
    /// Rewrites the uncompressed-size field of a named entry's central directory record, which is
    /// what ZipArchiveEntry.Length reports on read. The compressed payload is left untouched, so
    /// the archive's declared size and real size disagree -- the shape of a zip-bomb manifest.
    /// </summary>
    private static void PatchCentralDirectoryUncompressedSize(string zipPath, string entryName, uint fakeSize)
    {
        var bytes = File.ReadAllBytes(zipPath);
        var name = Encoding.ASCII.GetBytes(entryName);

        for (var i = 0; i + 46 + name.Length <= bytes.Length; i++)
        {
            // Central directory file header signature.
            if (bytes[i] != 0x50 || bytes[i + 1] != 0x4B || bytes[i + 2] != 0x01 || bytes[i + 3] != 0x02)
                continue;
            if (BitConverter.ToUInt16(bytes, i + 28) != name.Length)
                continue;

            var matches = true;
            for (var j = 0; j < name.Length; j++)
                if (bytes[i + 46 + j] != name[j]) { matches = false; break; }
            if (!matches) continue;

            Array.Copy(BitConverter.GetBytes(fakeSize), 0, bytes, i + 24, 4);
            File.WriteAllBytes(zipPath, bytes);
            return;
        }

        throw new InvalidOperationException("central directory record not found for " + entryName);
    }
}

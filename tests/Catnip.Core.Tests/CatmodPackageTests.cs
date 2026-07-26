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

    /// <summary>An otherwise-valid .catmod with extra entries appended, for the allowlist tests.</summary>
    private string BuildZipWithExtraEntries(string name, params string[] extraEntryNames)
    {
        var path = Path.Combine(_dir, name);
        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            AddEntry(zip, CatmodPackage.EntryManifest, CatnipJson.Serialize(ValidManifest()));
            AddEntry(zip, CatmodPackage.EntrySidecar, CatnipJson.Serialize(new SidecarManifest()));
            AddEntry(zip, CatmodPackage.EntryBundle, "bundle");
            AddEntry(zip, CatmodPackage.EntryDll, "dll");
            foreach (var extra in extraEntryNames)
                AddEntry(zip, extra, "payload");
        }
        return path;
    }

    private static List<string> ReadEntryNames(string path)
    {
        using (var zip = ZipFile.OpenRead(path))
            return zip.Entries.Select(e => e.FullName).ToList();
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

    // ---- The archive may contain only the five known entries ----

    /// <summary>
    /// A .catmod is an internet download that gets extracted onto a headset. Validate previously
    /// checked only that the four required entries were PRESENT, so an archive carrying any of
    /// these alongside them returned zero errors.
    /// </summary>
    [Theory]
    [InlineData("../../../../data/local/tmp/evil.so")]
    [InlineData("..\\..\\windows\\system32\\evil.dll")]
    [InlineData("extra/nested/payload.dll")]
    [InlineData("libmalice.so")]
    [InlineData("manifest.json.bak")]
    [InlineData("cover.png.exe")]
    [InlineData("subdir/")]
    [InlineData("/absolute/evil.so")]
    public void ReadRejectsEntryOutsideTheAllowlist(string extraEntry)
    {
        var path = BuildZipWithExtraEntries("extra-" + Guid.NewGuid().ToString("N") + ".catmod", extraEntry);

        var errors = CatmodPackage.Validate(path);

        // Named, so a user can tell which file to strip. Compared against the name as the archive
        // stores it, since ZipArchive normalises separators on write.
        var reported = Assert.Single(errors, e => e.StartsWith("unexpected entry:"));
        var storedName = ReadEntryNames(path).Single(n => !new[]
        {
            CatmodPackage.EntryManifest, CatmodPackage.EntryBundle,
            CatmodPackage.EntryDll, CatmodPackage.EntrySidecar,
        }.Contains(n));
        Assert.Contains(storedName, reported);
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    /// <summary>Several stowaways are each named, not just the first.</summary>
    [Fact]
    public void ReadReportsEveryUnexpectedEntry()
    {
        var path = BuildZipWithExtraEntries("many-extras.catmod", "a.so", "b/c.dll", "readme.txt");

        var errors = CatmodPackage.Validate(path);

        Assert.Equal(3, errors.Count(e => e.StartsWith("unexpected entry:")));
        Assert.Contains(errors, e => e.Contains("a.so"));
        Assert.Contains(errors, e => e.Contains("b/c.dll"));
        Assert.Contains(errors, e => e.Contains("readme.txt"));
    }

    /// <summary>
    /// The other half of the allowlist: it must not over-reject. All five legitimate names --
    /// including the optional cover -- still validate clean.
    /// </summary>
    [Fact]
    public void AllowlistAcceptsTheFiveKnownEntries()
    {
        var outPath = Path.Combine(_dir, "allowlist-ok.catmod");
        CatmodPackage.Pack(MakeSourceDir(withCover: true), outPath);

        Assert.Equal(
            new[] { CatmodPackage.EntryManifest, CatmodPackage.EntryBundle,
                    CatmodPackage.EntryDll, CatmodPackage.EntrySidecar, CatmodPackage.EntryCover }
                .OrderBy(n => n, StringComparer.Ordinal),
            ReadEntryNames(outPath).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Empty(CatmodPackage.Validate(outPath));
    }

    // ---- The sidecar declares a schema version, and it is honoured ----

    [Fact]
    public void ReadRejectsUnsupportedSidecarSchemaVersion()
    {
        var path = BuildZip("future-sidecar.catmod",
            CatnipJson.Serialize(ValidManifest()),
            "{\"schemaVersion\": 99, \"components\": []}");

        var error = Assert.Single(CatmodPackage.Validate(path));
        Assert.Contains("sidecar.json: schemaVersion 99", error);
        Assert.Contains("newer version of Catnip", error);
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    /// <summary>
    /// The reason schemaVersion exists. SidecarFieldKind throws on a member this build does not
    /// know, so a document from a future converter cannot deserialize -- the version must be read
    /// first, or the user sees an unintelligible converter error instead of "update your tool".
    /// </summary>
    [Fact]
    public void UnsupportedSidecarVersionIsReportedBeforeUnknownFieldKinds()
    {
        var path = BuildZip("future-kinds.catmod",
            CatnipJson.Serialize(ValidManifest()),
            "{\"schemaVersion\": 2, \"components\": [{\"id\": \"c-1\", \"fields\": "
            + "[{\"name\": \"rot\", \"kind\": \"quaternion\", \"value\": {}}]}]}");

        var error = Assert.Single(CatmodPackage.Validate(path));
        Assert.Contains("sidecar.json: schemaVersion 2", error);
        Assert.Contains("newer version of Catnip", error);
        Assert.DoesNotContain("unparseable", error);
        Assert.DoesNotContain("quaternion", error);
    }

    /// <summary>A sidecar that omits schemaVersion is version 1, matching SidecarManifest's default.</summary>
    [Fact]
    public void SidecarWithoutSchemaVersionIsAcceptedAsVersionOne()
    {
        var path = BuildZip("nover-sidecar.catmod",
            CatnipJson.Serialize(ValidManifest()), "{\"components\": []}");

        Assert.Empty(CatmodPackage.Validate(path));
        Assert.Equal(1, CatmodPackage.Read(path).Sidecar.SchemaVersion);
    }

    /// <summary>A malformed schemaVersion still reports as a parse failure, not as a version mismatch.</summary>
    [Fact]
    public void MalformedSidecarStillReportsAsUnparseable()
    {
        var path = BuildZip("badver-sidecar.catmod",
            CatnipJson.Serialize(ValidManifest()), "{\"schemaVersion\": \"one\", \"components\": []}");

        Assert.Contains(CatmodPackage.Validate(path), e => e.StartsWith("sidecar.json: unparseable"));
    }

    // ---- The sidecar's internal consistency is enforced through the package, not just standalone ----
    //
    // SidecarValidator has its own unit tests; these prove it is actually WIRED into pack (so a
    // converter cannot emit a broken .catmod) and read (so a broken one cannot install). A dangling
    // ComponentRef or duplicate id would otherwise only fail inside the bridge on the headset.

    private const string DanglingRefSidecar =
        "{\"components\":[{\"id\":\"c-1\",\"typeName\":\"T\",\"gameObjectPath\":\"Root\",\"fields\":"
        + "[{\"name\":\"ref\",\"kind\":\"componentRef\",\"value\":{\"componentId\":\"c-missing\"}}]}]}";

    private const string DuplicateIdSidecar =
        "{\"components\":[{\"id\":\"c-1\",\"typeName\":\"T\",\"gameObjectPath\":\"Root\"},"
        + "{\"id\":\"c-1\",\"typeName\":\"T\",\"gameObjectPath\":\"Root\"}]}";

    [Fact]
    public void PackRejectsSidecarWithDanglingComponentRef()
    {
        var src = MakeSourceDir();
        File.WriteAllText(Path.Combine(src, CatmodPackage.EntrySidecar), DanglingRefSidecar);
        var outPath = Path.Combine(_dir, "dangling.catmod");

        var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(src, outPath));
        Assert.Contains(ex.Errors, e => e.Contains("unknown component id") && e.Contains("c-missing"));
        Assert.False(File.Exists(outPath));
    }

    [Fact]
    public void ReadRejectsSidecarWithDuplicateComponentIds()
    {
        var path = BuildZip("dupids.catmod", CatnipJson.Serialize(ValidManifest()), DuplicateIdSidecar);

        Assert.Contains(CatmodPackage.Validate(path), e => e.Contains("duplicate component id"));
        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Read(path));
    }

    // ---- Pack rejects null arguments as the documented failure type ----

    /// <summary>
    /// Pack documents CatmodFormatException as its failure mode, and the Unity-editor converter
    /// will catch exactly that. A null argument used to escape as a raw ArgumentNullException from
    /// Path.Combine -- and a null outputFilePath got far enough to write a complete archive into
    /// the process's current working directory before failing.
    /// </summary>
    [Fact]
    public void PackRejectsNullArguments()
    {
        var src = MakeSourceDir();
        var cwdBefore = Directory.GetFiles(Directory.GetCurrentDirectory());

        var byDir = Assert.Throws<CatmodFormatException>(
            () => CatmodPackage.Pack(null!, Path.Combine(_dir, "nullsrc.catmod")));
        Assert.Contains(byDir.Errors, e => e.Contains("sourceDirectory"));

        var byOut = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(src, null!));
        Assert.Contains(byOut.Errors, e => e.Contains("outputFilePath"));

        var both = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Pack(null!, null!));
        Assert.Equal(2, both.Errors.Count);

        // No archive, and no transient ".tmp-<guid>" left in the working directory.
        Assert.False(File.Exists(Path.Combine(_dir, "nullsrc.catmod")));
        Assert.Equal(cwdBefore, Directory.GetFiles(Directory.GetCurrentDirectory()));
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

    // ---- Extract lays the allowlisted entries onto a device folder, by fixed name ----
    //
    // Whichever loader wins (MelonLoader or the Scotland2 fallback), the game reads mod files from
    // a folder on the headset, so a .catmod must be exploded into that folder. This is the format's
    // security boundary in action: a .catmod is an internet download, and extraction must place
    // ONLY the five known names at fixed destinations -- never honour a zip-internal path, never an
    // extract-all loop.

    [Fact]
    public void ExtractWritesEveryAllowlistedEntryByCanonicalName()
    {
        var outPath = Path.Combine(_dir, "extract-all.catmod");
        CatmodPackage.Pack(MakeSourceDir(withCover: true), outPath);
        var target = Path.Combine(_dir, "extracted-" + Guid.NewGuid().ToString("N"));

        var pkg = CatmodPackage.Extract(outPath, target);

        Assert.Equal("example-module", pkg.Manifest.Id);
        // Exactly the five names on disk, and nothing else.
        Assert.Equal(
            new[] { "Module.dll", "cover.png", "manifest.json", "module.bundle", "sidecar.json" }
                .OrderBy(n => n, StringComparer.Ordinal),
            Directory.GetFiles(target).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        // Payload bytes survive the pack -> extract round-trip.
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(target, "module.bundle")));
        Assert.Equal(new byte[] { 4, 5 }, File.ReadAllBytes(Path.Combine(target, "Module.dll")));
    }

    [Fact]
    public void ExtractCreatesTheTargetDirectoryWhenMissing()
    {
        var outPath = Path.Combine(_dir, "extract-mkdir.catmod");
        CatmodPackage.Pack(MakeSourceDir(), outPath);
        // The installer names mods/<id>/ before that folder exists; Extract creates the path.
        var target = Path.Combine(_dir, "does", "not", "exist", "yet");
        Assert.False(Directory.Exists(target));

        CatmodPackage.Extract(outPath, target);

        Assert.True(File.Exists(Path.Combine(target, "manifest.json")));
    }

    [Fact]
    public void ExtractOmitsTheCoverWhenAbsent()
    {
        var outPath = Path.Combine(_dir, "extract-nocover.catmod");
        CatmodPackage.Pack(MakeSourceDir(withCover: false), outPath);
        var target = Path.Combine(_dir, "extracted-nocover");

        CatmodPackage.Extract(outPath, target);

        Assert.False(File.Exists(Path.Combine(target, "cover.png")));
        Assert.True(File.Exists(Path.Combine(target, "module.bundle")));
    }

    /// <summary>Reinstalling a mod re-extracts over the previous copy.</summary>
    [Fact]
    public void ExtractOverwritesExistingFilesInTarget()
    {
        var outPath = Path.Combine(_dir, "extract-overwrite.catmod");
        CatmodPackage.Pack(MakeSourceDir(), outPath);
        var target = Path.Combine(_dir, "extracted-overwrite");
        Directory.CreateDirectory(target);
        File.WriteAllBytes(Path.Combine(target, "module.bundle"), new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });

        CatmodPackage.Extract(outPath, target);

        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(target, "module.bundle")));
    }

    /// <summary>
    /// The security property: an archive carrying a stowaway is rejected whole, before a single
    /// byte lands on the device -- not "extract the good files, skip the bad one".
    /// </summary>
    [Fact]
    public void ExtractRefusesAndWritesNothingForAnArchiveWithAStowaway()
    {
        var path = BuildZipWithExtraEntries("extract-stowaway.catmod", "libmalice.so", "../evil.so");
        var target = Path.Combine(_dir, "extracted-stowaway");
        Directory.CreateDirectory(target);

        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Extract(path, target));

        Assert.Empty(Directory.GetFiles(target));
    }

    [Fact]
    public void ExtractRefusesAnInvalidPackage()
    {
        var garbage = Path.Combine(_dir, "extract-garbage.catmod");
        File.WriteAllBytes(garbage, new byte[] { 1, 2, 3 });
        var target = Path.Combine(_dir, "extracted-garbage");

        Assert.Throws<CatmodFormatException>(() => CatmodPackage.Extract(garbage, target));
        // A package that never validated leaves no directory behind.
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void ExtractRejectsNullTargetDirectory()
    {
        var outPath = Path.Combine(_dir, "extract-nulltarget.catmod");
        CatmodPackage.Pack(MakeSourceDir(), outPath);

        var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Extract(outPath, null!));
        Assert.Contains(ex.Errors, e => e.Contains("targetDirectory"));
    }

    /// <summary>A target that is an existing file surfaces as the documented failure type, not a raw throw.</summary>
    [Fact]
    public void ExtractFailsCleanlyWhenTargetIsAnExistingFile()
    {
        var outPath = Path.Combine(_dir, "extract-targetisfile.catmod");
        CatmodPackage.Pack(MakeSourceDir(), outPath);
        var target = Path.Combine(_dir, "iam-a-file");
        File.WriteAllText(target, "not a directory");

        var ex = Assert.Throws<CatmodFormatException>(() => CatmodPackage.Extract(outPath, target));
        Assert.Contains(ex.Errors, e => e.Contains("cannot extract"));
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

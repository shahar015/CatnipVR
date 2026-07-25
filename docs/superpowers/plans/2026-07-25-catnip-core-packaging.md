# Catnip Core Packaging & Repo Tooling Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build `Catnip.Core` — the shared library defining the `.catmod` package format, sidecar script-reattachment data model, and repo index — plus the `Catnip.RepoTool` CLI that publishes a mod repository index.

**Architecture:** `Catnip.Core` is a netstandard2.0 class library consumed later by three very different hosts: the Unity-editor converter, the MelonLoader in-game bridge, and the repo CLI. It owns all data models and the zip package read/write logic. `Catnip.RepoTool` is a thin net8.0 console wrapper around `RepoIndexBuilder` (which lives in Core so it stays unit-testable).

**Tech Stack:** C# (7.3-compatible in Core), .NET 8 SDK 8.0.423, Newtonsoft.Json 13.0.3, System.IO.Compression (ZipArchive), xUnit.

## Global Constraints

- `Catnip.Core` MUST target `netstandard2.0` with C# 7.3-compatible syntax only (no target-typed `new`, no `init`, no records) — Unity editor and MelonLoader both consume it.
- JSON library is Newtonsoft.Json 13.0.3 everywhere (Unity and MelonLoader ship it; System.Text.Json is painful in Unity). No other runtime NuGet dependencies in Core.
- All JSON property names camelCase via explicit `[JsonProperty]` attributes; enums serialized as camelCase strings.
- Mod id format: regex `^[a-z0-9][a-z0-9-]{1,63}$`. Version format: strict `major.minor.patch` (`^\d+\.\d+\.\d+$`).
- `.catmod` entry names (exact): `manifest.json`, `module.bundle`, `Module.dll`, `sidecar.json`, `cover.png`. Cover is optional; the rest are required.
- v1 `moduleType` is `"regular"` only (`"needy"` reserved, rejected by validation).
- Repo layout: solution `Catnip.sln` at repo root, code under `src/<Project>/`, tests under `tests/<Project>.Tests/`.
- Commit after every green test cycle. Run tests with `dotnet test` from the repo root.

---

### Task 1: Solution scaffold + CatmodManifest model

**Files:**
- Create: `.gitignore`
- Create: `Catnip.sln`, `src/Catnip.Core/Catnip.Core.csproj`, `tests/Catnip.Core.Tests/Catnip.Core.Tests.csproj`
- Create: `src/Catnip.Core/CatnipJson.cs`
- Create: `src/Catnip.Core/CatmodManifest.cs`
- Test: `tests/Catnip.Core.Tests/CatmodManifestTests.cs`

**Interfaces:**
- Consumes: nothing (first task).
- Produces: `CatnipJson.Settings` (`JsonSerializerSettings`), `CatnipJson.Serialize(object) : string`, `CatnipJson.Deserialize<T>(string) : T`; `CatmodManifest` with properties `SchemaVersion:int`, `Id:string`, `Name:string`, `Version:string`, `Author:string`, `ModuleType:string`, `GameVersions:List<string>`, `Dependencies:List<string>`, `ManualUrl:string`. Every later task uses these exact names.

- [ ] **Step 1: Scaffold projects**

```powershell
dotnet new gitignore
dotnet new sln --name Catnip
dotnet new classlib -o src/Catnip.Core --framework netstandard2.0
dotnet new xunit -o tests/Catnip.Core.Tests --framework net8.0
dotnet sln add src/Catnip.Core tests/Catnip.Core.Tests
dotnet add tests/Catnip.Core.Tests reference src/Catnip.Core
dotnet add src/Catnip.Core package Newtonsoft.Json --version 13.0.3
Remove-Item src/Catnip.Core/Class1.cs, tests/Catnip.Core.Tests/UnitTest1.cs
```

- [ ] **Step 2: Write the failing test**

`tests/Catnip.Core.Tests/CatmodManifestTests.cs`:

```csharp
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
```

- [ ] **Step 3: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~CatmodManifestTests"`
Expected: build FAILURE — `CatnipJson` and `CatmodManifest` do not exist.

- [ ] **Step 4: Write minimal implementation**

`src/Catnip.Core/CatnipJson.cs`:

```csharp
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace Catnip.Core
{
    public static class CatnipJson
    {
        public static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            Converters = { new StringEnumConverter(new CamelCaseNamingStrategy()) },
        };

        public static string Serialize(object value)
        {
            return JsonConvert.SerializeObject(value, Settings);
        }

        public static T Deserialize<T>(string json)
        {
            return JsonConvert.DeserializeObject<T>(json, Settings);
        }
    }
}
```

`src/Catnip.Core/CatmodManifest.cs`:

```csharp
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Catnip.Core
{
    public sealed class CatmodManifest
    {
        [JsonProperty("schemaVersion")] public int SchemaVersion { get; set; } = 1;
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("author")] public string Author { get; set; }
        [JsonProperty("moduleType")] public string ModuleType { get; set; } = "regular";
        [JsonProperty("gameVersions")] public List<string> GameVersions { get; set; } = new List<string>();
        [JsonProperty("dependencies")] public List<string> Dependencies { get; set; } = new List<string>();
        [JsonProperty("manualUrl")] public string ManualUrl { get; set; }
    }
}
```

- [ ] **Step 5: Run test to verify it passes**

Run: `dotnet test --filter "FullyQualifiedName~CatmodManifestTests"`
Expected: PASS (2 tests).

- [ ] **Step 6: Commit**

```powershell
git add -A
git commit -m "feat: scaffold Catnip solution with CatmodManifest model"
```

---

### Task 2: Manifest validation

**Files:**
- Create: `src/Catnip.Core/ManifestValidator.cs`
- Test: `tests/Catnip.Core.Tests/ManifestValidatorTests.cs`

**Interfaces:**
- Consumes: `CatmodManifest` (Task 1).
- Produces: `ManifestValidator.Validate(CatmodManifest) : IReadOnlyList<string>` (empty list = valid; each entry is a human-readable error). Also `ManifestValidator.IdRegex` and `ManifestValidator.VersionRegex` (`static readonly Regex`) reused by later tasks.

- [ ] **Step 1: Write the failing test**

`tests/Catnip.Core.Tests/ManifestValidatorTests.cs`:

```csharp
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
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~ManifestValidatorTests"`
Expected: build FAILURE — `ManifestValidator` does not exist.

- [ ] **Step 3: Write minimal implementation**

`src/Catnip.Core/ManifestValidator.cs`:

```csharp
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Catnip.Core
{
    public static class ManifestValidator
    {
        public static readonly Regex IdRegex = new Regex("^[a-z0-9][a-z0-9-]{1,63}$", RegexOptions.Compiled);
        public static readonly Regex VersionRegex = new Regex(@"^\d+\.\d+\.\d+$", RegexOptions.Compiled);

        public static IReadOnlyList<string> Validate(CatmodManifest manifest)
        {
            var errors = new List<string>();
            if (manifest == null)
            {
                errors.Add("manifest: missing or unparseable");
                return errors;
            }

            if (manifest.SchemaVersion != 1)
                errors.Add("schemaVersion: must be 1");
            if (manifest.Id == null || !IdRegex.IsMatch(manifest.Id))
                errors.Add("id: must match ^[a-z0-9][a-z0-9-]{1,63}$");
            if (string.IsNullOrWhiteSpace(manifest.Name))
                errors.Add("name: must be non-empty");
            if (manifest.Version == null || !VersionRegex.IsMatch(manifest.Version))
                errors.Add("version: must be major.minor.patch (e.g. 1.2.3)");
            if (string.IsNullOrWhiteSpace(manifest.Author))
                errors.Add("author: must be non-empty");
            if (manifest.ModuleType != "regular")
                errors.Add("moduleType: only \"regular\" is supported in v1");
            if (manifest.GameVersions == null || manifest.GameVersions.Count == 0)
                errors.Add("gameVersions: must list at least one game version");
            else
            {
                foreach (var gv in manifest.GameVersions)
                    if (string.IsNullOrWhiteSpace(gv))
                        errors.Add("gameVersions: entries must be non-empty");
            }
            if (manifest.ManualUrl != null)
            {
                Uri uri;
                var ok = Uri.TryCreate(manifest.ManualUrl, UriKind.Absolute, out uri)
                         && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
                if (!ok)
                    errors.Add("manualUrl: must be an absolute http(s) URL");
            }
            if (manifest.Dependencies != null)
            {
                foreach (var dep in manifest.Dependencies)
                    if (dep == null || !IdRegex.IsMatch(dep))
                        errors.Add("dependencies: \"" + dep + "\" is not a valid mod id");
            }
            return errors;
        }
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test --filter "FullyQualifiedName~ManifestValidatorTests"`
Expected: PASS (all theories + facts).

- [ ] **Step 5: Commit**

```powershell
git add -A
git commit -m "feat: add manifest validation rules"
```

---

### Task 3: Sidecar data model

**Files:**
- Create: `src/Catnip.Core/Sidecar.cs`
- Test: `tests/Catnip.Core.Tests/SidecarTests.cs`

**Interfaces:**
- Consumes: `CatnipJson` (Task 1).
- Produces: `SidecarManifest { SchemaVersion:int, Components:List<SidecarComponent> }`; `SidecarComponent { Id:string, GameObjectPath:string, TypeName:string, Enabled:bool (default true), Fields:List<SidecarField> }`; `SidecarField { Name:string, Kind:SidecarFieldKind, ElementKind:SidecarFieldKind? (array element encoding; omitted otherwise), Value:JToken }`; `SidecarComponentRef { ComponentId:string }` (canonical payload for a `ComponentRef` field's `Value`, written via `JObject.FromObject` and read via `ToObject<SidecarComponentRef>()`); `enum SidecarFieldKind { Null, Boolean, Number, String, Enum, AssetRef, ObjectPath, ComponentRef, Array, Object }`. The converter (later plan) writes this; the bridge (later plan) replays it. This task defines shape + JSON round-trip only — no behavior.

  **Wire-format rules (binding on later plans):** `SidecarFieldKind` is serialized by an enum-level `StringEnumConverter`, which *throws* on an unrecognized name — so members may only be appended, never reordered or renamed, and `Null` must stay first (a default-initialized `Kind` means "no value"). `SidecarField.Value` pins `NullValueHandling.Include` so a `Null`-kind field loads as a `JTokenType.Null` token rather than a CLR null. `SidecarComponent.Id` is the addressing key — `GameObjectPath` alone is not unique (N same-type components per GameObject; sibling GameObjects may share a name).

  **Known gap, deliberately out of scope here:** `Id` uniqueness and `ComponentId` resolvability are unenforced. A converter emitting duplicate or dangling ids serializes cleanly and misresolves at runtime. Likewise, a hand-written document that *omits* the `value` key (rather than writing explicit `null`) still loads as a CLR null — `Include` governs nulls, not missing members. Both belong to a future sidecar-validator task, not to this shape-only model.

- [ ] **Step 1: Write the failing test**

`tests/Catnip.Core.Tests/SidecarTests.cs`:

```csharp
using Catnip.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Catnip.Core.Tests;

public class SidecarTests
{
    [Fact]
    public void RoundTripsAllFieldKinds()
    {
        var sidecar = new SidecarManifest
        {
            Components = new List<SidecarComponent>
            {
                new SidecarComponent
                {
                    GameObjectPath = "ModuleRoot/Display",
                    TypeName = "ExampleMod.ExampleModule, ExampleMod",
                    Fields = new List<SidecarField>
                    {
                        new SidecarField { Name = "count", Kind = SidecarFieldKind.Number, Value = new JValue(3) },
                        new SidecarField { Name = "label", Kind = SidecarFieldKind.String, Value = new JValue("hi") },
                        new SidecarField { Name = "on", Kind = SidecarFieldKind.Boolean, Value = new JValue(true) },
                        new SidecarField { Name = "mode", Kind = SidecarFieldKind.Enum, Value = new JValue("Fast") },
                        new SidecarField { Name = "clip", Kind = SidecarFieldKind.AssetRef, Value = new JValue("assets/sounds/beep.wav") },
                        new SidecarField { Name = "target", Kind = SidecarFieldKind.ObjectPath, Value = new JValue("ModuleRoot/Button") },
                        new SidecarField
                        {
                            Name = "buttonScript",
                            Kind = SidecarFieldKind.ComponentRef,
                            Value = JObject.FromObject(new { gameObjectPath = "ModuleRoot/Button", typeName = "ExampleMod.ButtonScript, ExampleMod" }),
                        },
                        new SidecarField { Name = "nothing", Kind = SidecarFieldKind.Null, Value = JValue.CreateNull() },
                    },
                },
            },
        };

        var json = CatnipJson.Serialize(sidecar);
        var back = CatnipJson.Deserialize<SidecarManifest>(json);

        var c = Assert.Single(back.Components);
        Assert.Equal("ModuleRoot/Display", c.GameObjectPath);
        Assert.Equal(8, c.Fields.Count);
        Assert.Equal(SidecarFieldKind.AssetRef, c.Fields[4].Kind);
        Assert.Equal("assets/sounds/beep.wav", c.Fields[4].Value!.Value<string>());
        Assert.Equal("ExampleMod.ButtonScript, ExampleMod", c.Fields[6].Value!["typeName"]!.Value<string>());
    }

    [Fact]
    public void SerializesKindAsCamelCaseString()
    {
        var f = new SidecarField { Name = "clip", Kind = SidecarFieldKind.AssetRef, Value = new JValue("x") };
        var json = CatnipJson.Serialize(f);
        Assert.Contains("\"assetRef\"", json);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~SidecarTests"`
Expected: build FAILURE — sidecar types do not exist.

- [ ] **Step 3: Write minimal implementation**

`src/Catnip.Core/Sidecar.cs`:

```csharp
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Catnip.Core
{
    public enum SidecarFieldKind
    {
        Null,
        Boolean,
        Number,
        String,
        Enum,
        AssetRef,
        ObjectPath,
        ComponentRef,
        Array,
    }

    public sealed class SidecarField
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("kind")] public SidecarFieldKind Kind { get; set; }
        [JsonProperty("value")] public JToken Value { get; set; }
    }

    public sealed class SidecarComponent
    {
        [JsonProperty("gameObjectPath")] public string GameObjectPath { get; set; }
        [JsonProperty("typeName")] public string TypeName { get; set; }
        [JsonProperty("fields")] public List<SidecarField> Fields { get; set; } = new List<SidecarField>();
    }

    public sealed class SidecarManifest
    {
        [JsonProperty("schemaVersion")] public int SchemaVersion { get; set; } = 1;
        [JsonProperty("components")] public List<SidecarComponent> Components { get; set; } = new List<SidecarComponent>();
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test --filter "FullyQualifiedName~SidecarTests"`
Expected: PASS (2 tests).

- [ ] **Step 5: Commit**

```powershell
git add -A
git commit -m "feat: add sidecar script-reattachment data model"
```

---

### Task 4: Catmod package pack/read/validate

**Files:**
- Create: `src/Catnip.Core/CatmodPackage.cs`
- Test: `tests/Catnip.Core.Tests/CatmodPackageTests.cs`

**Interfaces:**
- Consumes: `CatmodManifest`, `ManifestValidator`, `SidecarManifest`, `CatnipJson` (Tasks 1–3).
- Produces:
  - `CatmodPackage.EntryManifest = "manifest.json"`, `.EntryBundle = "module.bundle"`, `.EntryDll = "Module.dll"`, `.EntrySidecar = "sidecar.json"`, `.EntryCover = "cover.png"` (`const string`).
  - `CatmodPackage.Pack(string sourceDirectory, string outputFilePath) : CatmodManifest` — throws `CatmodFormatException` listing problems if the directory is not a valid package layout.
  - `CatmodPackage.Validate(string filePath) : IReadOnlyList<string>` — empty = valid.
  - `CatmodPackage.Read(string filePath) : CatmodPackage` — throws `CatmodFormatException` if invalid; instance exposes `Manifest:CatmodManifest`, `Sidecar:SidecarManifest`, `HasCover:bool`, `FilePath:string`, `FileSizeBytes:long`, `Sha256Hex:string` (lowercase hex).
  - `CatmodFormatException : Exception` with `Errors : IReadOnlyList<string>`.

- [ ] **Step 1: Write the failing test**

`tests/Catnip.Core.Tests/CatmodPackageTests.cs`:

```csharp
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
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~CatmodPackageTests"`
Expected: build FAILURE — `CatmodPackage`, `CatmodFormatException` do not exist.

- [ ] **Step 3: Write minimal implementation**

`src/Catnip.Core/CatmodPackage.cs`:

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Catnip.Core
{
    public sealed class CatmodFormatException : Exception
    {
        public IReadOnlyList<string> Errors { get; }

        public CatmodFormatException(IReadOnlyList<string> errors)
            : base("Invalid .catmod package: " + string.Join("; ", errors))
        {
            Errors = errors;
        }
    }

    public sealed class CatmodPackage
    {
        public const string EntryManifest = "manifest.json";
        public const string EntryBundle = "module.bundle";
        public const string EntryDll = "Module.dll";
        public const string EntrySidecar = "sidecar.json";
        public const string EntryCover = "cover.png";

        private static readonly string[] RequiredEntries = { EntryManifest, EntryBundle, EntryDll, EntrySidecar };

        public CatmodManifest Manifest { get; private set; }
        public SidecarManifest Sidecar { get; private set; }
        public bool HasCover { get; private set; }
        public string FilePath { get; private set; }
        public long FileSizeBytes { get; private set; }
        public string Sha256Hex { get; private set; }

        private CatmodPackage() { }

        public static CatmodManifest Pack(string sourceDirectory, string outputFilePath)
        {
            var errors = new List<string>();
            foreach (var entry in RequiredEntries)
                if (!File.Exists(Path.Combine(sourceDirectory, entry)))
                    errors.Add("missing required file: " + entry);

            CatmodManifest manifest = null;
            var manifestPath = Path.Combine(sourceDirectory, EntryManifest);
            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = CatnipJson.Deserialize<CatmodManifest>(File.ReadAllText(manifestPath));
                }
                catch (Exception ex)
                {
                    errors.Add("manifest.json: unparseable (" + ex.Message + ")");
                }
                if (manifest != null)
                    errors.AddRange(ManifestValidator.Validate(manifest));
            }

            var sidecarPath = Path.Combine(sourceDirectory, EntrySidecar);
            if (File.Exists(sidecarPath))
            {
                try
                {
                    var sidecar = CatnipJson.Deserialize<SidecarManifest>(File.ReadAllText(sidecarPath));
                    if (sidecar == null) errors.Add("sidecar.json: empty");
                }
                catch (Exception ex)
                {
                    errors.Add("sidecar.json: unparseable (" + ex.Message + ")");
                }
            }

            if (errors.Count > 0)
                throw new CatmodFormatException(errors);

            using (var stream = new FileStream(outputFilePath, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var entry in RequiredEntries)
                    zip.CreateEntryFromFile(Path.Combine(sourceDirectory, entry), entry);
                var coverPath = Path.Combine(sourceDirectory, EntryCover);
                if (File.Exists(coverPath))
                    zip.CreateEntryFromFile(coverPath, EntryCover);
            }
            return manifest;
        }

        public static IReadOnlyList<string> Validate(string filePath)
        {
            var errors = new List<string>();
            ReadInternal(filePath, errors);
            return errors;
        }

        public static CatmodPackage Read(string filePath)
        {
            var errors = new List<string>();
            var pkg = ReadInternal(filePath, errors);
            if (errors.Count > 0 || pkg == null)
                throw new CatmodFormatException(errors);
            return pkg;
        }

        private static CatmodPackage ReadInternal(string filePath, List<string> errors)
        {
            if (!File.Exists(filePath))
            {
                errors.Add("file not found: " + filePath);
                return null;
            }

            try
            {
                using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (var required in RequiredEntries)
                        if (zip.GetEntry(required) == null)
                            errors.Add("missing required entry: " + required);
                    if (errors.Count > 0)
                        return null;

                    var manifest = DeserializeEntry<CatmodManifest>(zip, EntryManifest, errors);
                    var sidecar = DeserializeEntry<SidecarManifest>(zip, EntrySidecar, errors);
                    if (manifest != null)
                        errors.AddRange(ManifestValidator.Validate(manifest));
                    if (errors.Count > 0)
                        return null;

                    return new CatmodPackage
                    {
                        Manifest = manifest,
                        Sidecar = sidecar,
                        HasCover = zip.GetEntry(EntryCover) != null,
                        FilePath = filePath,
                        FileSizeBytes = new FileInfo(filePath).Length,
                        Sha256Hex = ComputeSha256(filePath),
                    };
                }
            }
            catch (InvalidDataException)
            {
                errors.Add("not a valid zip archive");
                return null;
            }
        }

        private static T DeserializeEntry<T>(ZipArchive zip, string entryName, List<string> errors) where T : class
        {
            try
            {
                using (var reader = new StreamReader(zip.GetEntry(entryName).Open()))
                {
                    var value = CatnipJson.Deserialize<T>(reader.ReadToEnd());
                    if (value == null) errors.Add(entryName + ": empty");
                    return value;
                }
            }
            catch (Exception ex)
            {
                errors.Add(entryName + ": unparseable (" + ex.Message + ")");
                return null;
            }
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                var hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test --filter "FullyQualifiedName~CatmodPackageTests"`
Expected: PASS (6 tests). Note `PackRejectsMissingRequiredFile` asserts no output file is created on failure — validation happens before the zip is opened for writing.

- [ ] **Step 5: Commit**

```powershell
git add -A
git commit -m "feat: add catmod package pack/read/validate"
```

---

### Task 5: Repo index builder

**Files:**
- Create: `src/Catnip.Core/RepoIndex.cs`
- Test: `tests/Catnip.Core.Tests/RepoIndexBuilderTests.cs`

**Interfaces:**
- Consumes: `CatmodPackage.Read` (Task 4), `CatnipJson` (Task 1).
- Produces:
  - `RepoIndex { SchemaVersion:int, GeneratedAtUtc:string, Mods:List<RepoIndexEntry> }` (JSON: `schemaVersion`, `generatedAtUtc`, `mods`).
  - `RepoIndexEntry { Id, Name, Version, Author, ModuleType, GameVersions:List<string>, ManualUrl, DownloadUrl, Sha256:string, FileSizeBytes:long }` (camelCase JSON like all models).
  - `RepoIndexBuilder.Build(IReadOnlyList<string> catmodFilePaths, string baseUrl, string generatedAtUtcIso) : RepoIndex` — throws `InvalidOperationException` naming the offending file on an invalid package or duplicate mod id; entries sorted by id; `DownloadUrl = baseUrl (trailing slash trimmed) + "/" + Uri.EscapeDataString(fileName)` — the file-name segment is percent-encoded (unchanged for plain `<id>.catmod` names, which contain nothing escapable). `Build` also rejects two packages whose file names collide case-insensitively, since those would produce one URL for two mods and fail sha256 on a user's headset.

- [ ] **Step 1: Write the failing test**

`tests/Catnip.Core.Tests/RepoIndexBuilderTests.cs`:

```csharp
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
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~RepoIndexBuilderTests"`
Expected: build FAILURE — `RepoIndex`, `RepoIndexBuilder` do not exist.

- [ ] **Step 3: Write minimal implementation**

`src/Catnip.Core/RepoIndex.cs`:

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Catnip.Core
{
    public sealed class RepoIndexEntry
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("author")] public string Author { get; set; }
        [JsonProperty("moduleType")] public string ModuleType { get; set; }
        [JsonProperty("gameVersions")] public List<string> GameVersions { get; set; } = new List<string>();
        [JsonProperty("manualUrl")] public string ManualUrl { get; set; }
        [JsonProperty("downloadUrl")] public string DownloadUrl { get; set; }
        [JsonProperty("sha256")] public string Sha256 { get; set; }
        [JsonProperty("fileSizeBytes")] public long FileSizeBytes { get; set; }
    }

    public sealed class RepoIndex
    {
        [JsonProperty("schemaVersion")] public int SchemaVersion { get; set; } = 1;
        [JsonProperty("generatedAtUtc")] public string GeneratedAtUtc { get; set; }
        [JsonProperty("mods")] public List<RepoIndexEntry> Mods { get; set; } = new List<RepoIndexEntry>();
    }

    public static class RepoIndexBuilder
    {
        public static RepoIndex Build(IReadOnlyList<string> catmodFilePaths, string baseUrl, string generatedAtUtcIso)
        {
            var trimmedBase = baseUrl.TrimEnd('/');
            var entries = new List<RepoIndexEntry>();
            var seenIds = new HashSet<string>();

            foreach (var path in catmodFilePaths)
            {
                CatmodPackage pkg;
                try
                {
                    pkg = CatmodPackage.Read(path);
                }
                catch (CatmodFormatException ex)
                {
                    throw new InvalidOperationException(
                        Path.GetFileName(path) + ": " + string.Join("; ", ex.Errors));
                }

                if (!seenIds.Add(pkg.Manifest.Id))
                    throw new InvalidOperationException(
                        "duplicate mod id \"" + pkg.Manifest.Id + "\" (" + Path.GetFileName(path) + ")");

                entries.Add(new RepoIndexEntry
                {
                    Id = pkg.Manifest.Id,
                    Name = pkg.Manifest.Name,
                    Version = pkg.Manifest.Version,
                    Author = pkg.Manifest.Author,
                    ModuleType = pkg.Manifest.ModuleType,
                    GameVersions = pkg.Manifest.GameVersions,
                    ManualUrl = pkg.Manifest.ManualUrl,
                    DownloadUrl = trimmedBase + "/" + Path.GetFileName(path),
                    Sha256 = pkg.Sha256Hex,
                    FileSizeBytes = pkg.FileSizeBytes,
                });
            }

            return new RepoIndex
            {
                GeneratedAtUtc = generatedAtUtcIso,
                Mods = entries.OrderBy(e => e.Id, StringComparer.Ordinal).ToList(),
            };
        }
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test --filter "FullyQualifiedName~RepoIndexBuilderTests"`
Expected: PASS (3 tests).

- [ ] **Step 5: Commit**

```powershell
git add -A
git commit -m "feat: add repo index builder"
```

---

### Task 6: Catnip.RepoTool CLI

**Files:**
- Create: `src/Catnip.RepoTool/Catnip.RepoTool.csproj`, `src/Catnip.RepoTool/Program.cs`
- Test: `tests/Catnip.Core.Tests/RepoToolArgsTests.cs` (arg parsing lives in Core so it's testable)
- Create: `src/Catnip.Core/RepoToolArgs.cs`

**Interfaces:**
- Consumes: `RepoIndexBuilder.Build`, `CatnipJson` (Tasks 1, 5).
- Produces: `RepoToolArgs.Parse(string[] args) : RepoToolArgs` with `ModsDirectory:string`, `BaseUrl:string`, `OutputPath:string`, `Error:string` (null when valid); the `catnip-repo` executable: `dotnet run --project src/Catnip.RepoTool -- --mods <dir> --base-url <url> --out <file>` exits 0 and writes `index.json`, or exits 1 printing the error.

- [ ] **Step 1: Write the failing test**

`tests/Catnip.Core.Tests/RepoToolArgsTests.cs`:

```csharp
using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

public class RepoToolArgsTests
{
    [Fact]
    public void ParsesAllArguments()
    {
        var args = RepoToolArgs.Parse(new[]
            { "--mods", "mods-dir", "--base-url", "https://x.example/repo", "--out", "index.json" });
        Assert.Null(args.Error);
        Assert.Equal("mods-dir", args.ModsDirectory);
        Assert.Equal("https://x.example/repo", args.BaseUrl);
        Assert.Equal("index.json", args.OutputPath);
    }

    [Theory]
    [InlineData((object)new string[0])]
    [InlineData((object)new[] { "--mods", "dir" })]
    [InlineData((object)new[] { "--mods", "dir", "--base-url", "https://x.example" })]
    [InlineData((object)new[] { "--mods", "dir", "--base-url", "https://x.example", "--out" })]
    [InlineData((object)new[] { "--unknown", "x", "--mods", "d", "--base-url", "u", "--out", "o" })]
    public void ReportsErrorForBadArguments(string[] argv)
    {
        Assert.NotNull(RepoToolArgs.Parse(argv).Error);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~RepoToolArgsTests"`
Expected: build FAILURE — `RepoToolArgs` does not exist.

- [ ] **Step 3: Write implementation**

`src/Catnip.Core/RepoToolArgs.cs`:

```csharp
namespace Catnip.Core
{
    public sealed class RepoToolArgs
    {
        public string ModsDirectory { get; private set; }
        public string BaseUrl { get; private set; }
        public string OutputPath { get; private set; }
        public string Error { get; private set; }

        public const string Usage =
            "usage: catnip-repo --mods <directory of .catmod files> --base-url <download base url> --out <index.json path>";

        public static RepoToolArgs Parse(string[] args)
        {
            var result = new RepoToolArgs();
            for (var i = 0; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length)
                {
                    result.Error = "missing value for " + args[i];
                    return result;
                }
                switch (args[i])
                {
                    case "--mods": result.ModsDirectory = args[i + 1]; break;
                    case "--base-url": result.BaseUrl = args[i + 1]; break;
                    case "--out": result.OutputPath = args[i + 1]; break;
                    default:
                        result.Error = "unknown argument: " + args[i];
                        return result;
                }
            }
            if (result.ModsDirectory == null || result.BaseUrl == null || result.OutputPath == null)
                result.Error = "missing required arguments";
            return result;
        }
    }
}
```

Scaffold the CLI project:

```powershell
dotnet new console -o src/Catnip.RepoTool --framework net8.0
dotnet sln add src/Catnip.RepoTool
dotnet add src/Catnip.RepoTool reference src/Catnip.Core
```

`src/Catnip.RepoTool/Program.cs` (replace generated content):

```csharp
using Catnip.Core;

var parsed = RepoToolArgs.Parse(args);
if (parsed.Error != null)
{
    Console.Error.WriteLine("error: " + parsed.Error);
    Console.Error.WriteLine(RepoToolArgs.Usage);
    return 1;
}

if (!Directory.Exists(parsed.ModsDirectory))
{
    Console.Error.WriteLine("error: mods directory not found: " + parsed.ModsDirectory);
    return 1;
}

var catmods = Directory.GetFiles(parsed.ModsDirectory, "*.catmod").OrderBy(p => p, StringComparer.Ordinal).ToList();
if (catmods.Count == 0)
{
    Console.Error.WriteLine("error: no .catmod files in " + parsed.ModsDirectory);
    return 1;
}

try
{
    var index = RepoIndexBuilder.Build(catmods, parsed.BaseUrl, DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
    File.WriteAllText(parsed.OutputPath, CatnipJson.Serialize(index));
    Console.WriteLine("wrote " + parsed.OutputPath + " with " + index.Mods.Count + " mod(s)");
    return 0;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test`
Expected: PASS — full suite (Tasks 1–6 tests) green.

- [ ] **Step 5: Smoke-test the CLI's two failure paths** (the success path is covered by `RepoIndexBuilderTests`)

```powershell
$tmp = Join-Path $env:TEMP ("catnip-smoke-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force "$tmp/mods" | Out-Null
dotnet run --project src/Catnip.RepoTool -- --mods "$tmp/mods" --base-url https://x.example --out "$tmp/index.json"
# Expected: exit code 1, "error: no .catmod files in ..."
dotnet run --project src/Catnip.RepoTool -- --oops
# Expected: exit code 1, "error: missing value for --oops" followed by the usage line.
# (Not "unknown argument" — the `i + 1 >= args.Length` check runs before the switch,
#  so a lone trailing token never reaches the default arm. Use `--oops x` to see
#  "error: unknown argument: --oops".)
Remove-Item -Recurse -Force $tmp
```

Expected: both invocations exit 1 with the messages shown above.

- [ ] **Step 6: Commit**

```powershell
git add -A
git commit -m "feat: add catnip-repo CLI for building repo index"
```

---

## Self-Review Notes

- **Spec coverage (this plan's slice):** `.catmod` format ✔ (Task 4 + entry names match spec), sidecar data model ✔ (Task 3; semantics land with converter/bridge plans), repo index with game-version pinning data ✔ (Task 5 carries `gameVersions` through), sha256/fileSize for download integrity ✔. Web app, agent, bridge, converter, and P0 recon are explicitly separate future plans per the scope check.
- **Type consistency:** `CatnipJson.Serialize/Deserialize`, `ManifestValidator.Validate`, `CatmodPackage.Pack/Read/Validate`, `RepoIndexBuilder.Build`, `RepoToolArgs.Parse` used identically across tasks; entry-name constants defined once in Task 4.
- **Placeholder scan:** all steps carry real code and exact commands; no TBDs.

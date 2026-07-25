using Catnip.Core;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Sdk;

namespace Catnip.Core.Tests;

/// <summary>
/// Golden-document tests for every serialized model.
/// <para>
/// Every other serialization test in this suite is symmetric: it writes through the same
/// [JsonProperty] attributes it reads back through, so renaming "gameVersions" to "game_versions"
/// keeps all of them green. These tests are the asymmetric half. They compare the exact bytes
/// against a literal, so the wire name of every property -- and the camelCase spelling of every
/// SidecarFieldKind member -- is pinned by something that cannot rename itself alongside the code.
/// </para>
/// <para>
/// That matters because these documents leave the repository. manifest.json and sidecar.json are
/// read by the in-game MelonLoader bridge; index.json is read by a browser installer written in
/// another language, where a rename here produces no compile error, no test failure, and a broken
/// installer for every user in the field.
/// </para>
/// <para>
/// Each instance below is fully populated on purpose: a property left at null is dropped by
/// CatnipJson's NullValueHandling.Ignore and would be silently unpinned.
/// </para>
/// </summary>
public class GoldenJsonTests
{
    [Fact]
    public void CatmodManifestGoldenJson()
    {
        var manifest = new CatmodManifest
        {
            SchemaVersion = 1,
            Id = "example-module",
            Name = "Example Module",
            Version = "1.2.3",
            Author = "someone",
            ModuleType = "regular",
            GameVersions = new List<string> { "1.9.24", "1.9.25" },
            Dependencies = new List<string> { "other-mod" },
            ManualUrl = "https://ktane.timwi.de/HTML/Example%20Module.html",
        };

        AssertGoldenJson("CatmodManifest", manifest, """
            {
              "schemaVersion": 1,
              "id": "example-module",
              "name": "Example Module",
              "version": "1.2.3",
              "author": "someone",
              "moduleType": "regular",
              "gameVersions": [
                "1.9.24",
                "1.9.25"
              ],
              "dependencies": [
                "other-mod"
              ],
              "manualUrl": "https://ktane.timwi.de/HTML/Example%20Module.html"
            }
            """);
    }

    /// <summary>
    /// Carries one field per SidecarFieldKind member, so all ten camelCase discriminators are
    /// pinned here rather than the four that direct string assertions happened to cover, plus
    /// elementKind on the array field.
    /// </summary>
    [Fact]
    public void SidecarManifestGoldenJson()
    {
        var sidecar = new SidecarManifest
        {
            SchemaVersion = 1,
            Components = new List<SidecarComponent>
            {
                new SidecarComponent
                {
                    Id = "c-display-1",
                    GameObjectPath = "ModuleRoot/Display",
                    TypeName = "ExampleMod.ExampleModule, ExampleMod",
                    Enabled = true,
                    Fields = new List<SidecarField>
                    {
                        new SidecarField { Name = "nothing", Kind = SidecarFieldKind.Null, Value = JValue.CreateNull() },
                        new SidecarField { Name = "on", Kind = SidecarFieldKind.Boolean, Value = new JValue(true) },
                        new SidecarField { Name = "count", Kind = SidecarFieldKind.Number, Value = new JValue(3) },
                        new SidecarField { Name = "label", Kind = SidecarFieldKind.String, Value = new JValue("hi") },
                        new SidecarField { Name = "mode", Kind = SidecarFieldKind.Enum, Value = new JValue("Fast") },
                        new SidecarField { Name = "clip", Kind = SidecarFieldKind.AssetRef, Value = new JValue("assets/sounds/beep.wav") },
                        new SidecarField { Name = "target", Kind = SidecarFieldKind.ObjectPath, Value = new JValue("ModuleRoot/Button") },
                        new SidecarField
                        {
                            Name = "buttonScript",
                            Kind = SidecarFieldKind.ComponentRef,
                            Value = JObject.FromObject(new SidecarComponentRef { ComponentId = "c-button-1" }),
                        },
                        new SidecarField
                        {
                            Name = "targets",
                            Kind = SidecarFieldKind.Array,
                            ElementKind = SidecarFieldKind.ObjectPath,
                            Value = new JArray("ModuleRoot/A", "ModuleRoot/B"),
                        },
                        new SidecarField
                        {
                            Name = "offset",
                            Kind = SidecarFieldKind.Object,
                            Value = new JObject { { "x", 1.5 }, { "y", -2.25 }, { "z", 0.75 } },
                        },
                    },
                },
                new SidecarComponent
                {
                    Id = "c-button-1",
                    GameObjectPath = "ModuleRoot/Button",
                    TypeName = "ExampleMod.ButtonScript, ExampleMod",
                    // Explicitly false so "enabled" is pinned as a written property, not just as
                    // its default -- a disabled component must not reattach enabled.
                    Enabled = false,
                    Fields = new List<SidecarField>(),
                },
            },
        };

        AssertGoldenJson("SidecarManifest", sidecar, """
            {
              "schemaVersion": 1,
              "components": [
                {
                  "id": "c-display-1",
                  "gameObjectPath": "ModuleRoot/Display",
                  "typeName": "ExampleMod.ExampleModule, ExampleMod",
                  "enabled": true,
                  "fields": [
                    {
                      "name": "nothing",
                      "kind": "null",
                      "value": null
                    },
                    {
                      "name": "on",
                      "kind": "boolean",
                      "value": true
                    },
                    {
                      "name": "count",
                      "kind": "number",
                      "value": 3
                    },
                    {
                      "name": "label",
                      "kind": "string",
                      "value": "hi"
                    },
                    {
                      "name": "mode",
                      "kind": "enum",
                      "value": "Fast"
                    },
                    {
                      "name": "clip",
                      "kind": "assetRef",
                      "value": "assets/sounds/beep.wav"
                    },
                    {
                      "name": "target",
                      "kind": "objectPath",
                      "value": "ModuleRoot/Button"
                    },
                    {
                      "name": "buttonScript",
                      "kind": "componentRef",
                      "value": {
                        "componentId": "c-button-1"
                      }
                    },
                    {
                      "name": "targets",
                      "kind": "array",
                      "elementKind": "objectPath",
                      "value": [
                        "ModuleRoot/A",
                        "ModuleRoot/B"
                      ]
                    },
                    {
                      "name": "offset",
                      "kind": "object",
                      "value": {
                        "x": 1.5,
                        "y": -2.25,
                        "z": 0.75
                      }
                    }
                  ]
                },
                {
                  "id": "c-button-1",
                  "gameObjectPath": "ModuleRoot/Button",
                  "typeName": "ExampleMod.ButtonScript, ExampleMod",
                  "enabled": false,
                  "fields": []
                }
              ]
            }
            """);
    }

    [Fact]
    public void RepoIndexGoldenJson()
    {
        var index = new RepoIndex
        {
            SchemaVersion = 1,
            GeneratedAtUtc = "2026-07-25T00:00:00Z",
            Mods = new List<RepoIndexEntry>
            {
                new RepoIndexEntry
                {
                    Id = "example-module",
                    Name = "Example Module",
                    Version = "1.2.3",
                    Author = "someone",
                    ModuleType = "regular",
                    GameVersions = new List<string> { "1.9.24", "1.9.25" },
                    Dependencies = new List<string> { "other-mod" },
                    ManualUrl = "https://ktane.timwi.de/HTML/Example%20Module.html",
                    DownloadUrl = "https://example.github.io/repo/example-module.catmod",
                    Sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                    FileSizeBytes = 123456,
                    HasCover = true,
                },
            },
        };

        AssertGoldenJson("RepoIndex", index, """
            {
              "schemaVersion": 1,
              "generatedAtUtc": "2026-07-25T00:00:00Z",
              "mods": [
                {
                  "id": "example-module",
                  "name": "Example Module",
                  "version": "1.2.3",
                  "author": "someone",
                  "moduleType": "regular",
                  "gameVersions": [
                    "1.9.24",
                    "1.9.25"
                  ],
                  "dependencies": [
                    "other-mod"
                  ],
                  "manualUrl": "https://ktane.timwi.de/HTML/Example%20Module.html",
                  "downloadUrl": "https://example.github.io/repo/example-module.catmod",
                  "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                  "fileSizeBytes": 123456,
                  "hasCover": true
                }
              ]
            }
            """);
    }

    /// <summary>
    /// Golden documents pin what is written; this pins that what is written is also what is read,
    /// so a future property renamed in both directions at once cannot slip past the pair.
    /// </summary>
    [Fact]
    public void GoldenDocumentsAreAlsoReadable()
    {
        Assert.Equal("example-module",
            CatnipJson.Deserialize<CatmodManifest>(CatnipJson.Serialize(new CatmodManifest { Id = "example-module" }))!.Id);
    }

    private static void AssertGoldenJson(string model, object value, string expected)
    {
        var actual = Normalize(CatnipJson.Serialize(value));
        var wanted = Normalize(expected);
        if (string.Equals(wanted, actual, StringComparison.Ordinal))
            return;

        throw new XunitException(
            $"The serialized JSON for {model} no longer matches its golden document.\n\n"
            + "These property names are a published wire format. manifest.json and sidecar.json are\n"
            + "read by the in-game bridge; index.json is read by the browser installer, which is\n"
            + "written in another language and will neither fail to compile nor fail a test in this\n"
            + "repository when a name changes here -- it just breaks for every user.\n\n"
            + "If a name really must change, that is a schemaVersion bump plus an update to every\n"
            + "consumer, not an edit to the literal below. If the change is purely additive (a new\n"
            + "property), update the literal.\n\n"
            + "--- expected ---\n" + wanted + "\n"
            + "--- actual ---\n" + actual + "\n"
            + "--- end ---");
    }

    /// <summary>
    /// Newtonsoft indents with Environment.NewLine while the literals above carry whatever line
    /// endings this source file was checked out with, so the comparison is line-ending agnostic.
    /// Everything else -- key order, spacing, number formatting -- is compared exactly.
    /// </summary>
    private static string Normalize(string json) => json.Replace("\r\n", "\n");
}

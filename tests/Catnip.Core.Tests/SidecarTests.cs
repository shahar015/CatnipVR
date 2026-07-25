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

    [Fact]
    public void NullKindFieldRoundTripsAsNullTokenNotClrNull()
    {
        var sidecar = new SidecarManifest
        {
            Components = new List<SidecarComponent>
            {
                new SidecarComponent
                {
                    GameObjectPath = "ModuleRoot",
                    TypeName = "ExampleMod.ExampleModule, ExampleMod",
                    Fields = new List<SidecarField>
                    {
                        new SidecarField { Name = "nothing", Kind = SidecarFieldKind.Null, Value = JValue.CreateNull() },
                    },
                },
            },
        };

        var json = CatnipJson.Serialize(sidecar);

        // The null value must survive serialization despite CatnipJson's global
        // NullValueHandling.Ignore, otherwise the property vanishes from the document.
        Assert.Contains("\"value\": null", json);

        var back = CatnipJson.Deserialize<SidecarManifest>(json);
        var f = Assert.Single(Assert.Single(back.Components).Fields);

        Assert.Equal(SidecarFieldKind.Null, f.Kind);
        Assert.NotNull(f.Value);
        Assert.Equal(JTokenType.Null, f.Value!.Type);
    }

    [Fact]
    public void ArrayKindRoundTripsElementValues()
    {
        var sidecar = new SidecarManifest
        {
            Components = new List<SidecarComponent>
            {
                new SidecarComponent
                {
                    GameObjectPath = "ModuleRoot",
                    TypeName = "ExampleMod.ExampleModule, ExampleMod",
                    Fields = new List<SidecarField>
                    {
                        new SidecarField { Name = "codes", Kind = SidecarFieldKind.Array, Value = new JArray(1, 2, 3) },
                    },
                },
            },
        };

        var back = CatnipJson.Deserialize<SidecarManifest>(CatnipJson.Serialize(sidecar));
        var f = Assert.Single(Assert.Single(back.Components).Fields);

        Assert.Equal(SidecarFieldKind.Array, f.Kind);
        var arr = Assert.IsType<JArray>(f.Value);
        Assert.Equal(new[] { 1, 2, 3 }, arr.Select(t => t.Value<int>()));
    }

    [Fact]
    public void SchemaVersionDefaultsToOne()
    {
        Assert.Equal(1, new SidecarManifest().SchemaVersion);
    }
}

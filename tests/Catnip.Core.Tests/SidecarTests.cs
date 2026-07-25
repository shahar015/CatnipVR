using Catnip.Core;
using Newtonsoft.Json;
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
                            Value = JObject.FromObject(new SidecarComponentRef { ComponentId = "c-button-1" }),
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
        Assert.Equal("c-button-1", c.Fields[6].Value!.ToObject<SidecarComponentRef>()!.ComponentId);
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

        // The null value must be present in the document as an explicit JSON null, not
        // omitted by CatnipJson's global NullValueHandling.Ignore.
        var written = JObject.Parse(json)["components"]![0]!["fields"]![0]!["value"];
        Assert.NotNull(written);
        Assert.Equal(JTokenType.Null, written!.Type);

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

    [Fact]
    public void ObjectKindRoundTripsNestedSerializableValue()
    {
        var field = new SidecarField
        {
            Name = "offset",
            Kind = SidecarFieldKind.Object,
            Value = JObject.FromObject(new { x = 1.5, y = -2.0, z = 0.25 }),
        };

        var back = CatnipJson.Deserialize<SidecarField>(CatnipJson.Serialize(field));

        Assert.Equal(SidecarFieldKind.Object, back.Kind);
        var obj = Assert.IsType<JObject>(back.Value);
        Assert.Equal(1.5, obj["x"]!.Value<double>());
        Assert.Equal(-2.0, obj["y"]!.Value<double>());
        Assert.Equal(0.25, obj["z"]!.Value<double>());
    }

    [Fact]
    public void ArrayFieldCarriesElementKind()
    {
        var field = new SidecarField
        {
            Name = "targets",
            Kind = SidecarFieldKind.Array,
            ElementKind = SidecarFieldKind.ObjectPath,
            Value = new JArray("ModuleRoot/A", "ModuleRoot/B"),
        };

        var json = CatnipJson.Serialize(field);
        Assert.Contains("\"objectPath\"", json);

        var back = CatnipJson.Deserialize<SidecarField>(json);

        Assert.Equal(SidecarFieldKind.Array, back.Kind);
        Assert.Equal(SidecarFieldKind.ObjectPath, back.ElementKind);
        Assert.Equal(new[] { "ModuleRoot/A", "ModuleRoot/B" }, ((JArray)back.Value!).Select(t => t.Value<string>()));
    }

    [Fact]
    public void ElementKindIsOmittedForNonArrayFields()
    {
        var field = new SidecarField { Name = "label", Kind = SidecarFieldKind.String, Value = new JValue("hi") };

        var json = CatnipJson.Serialize(field);
        Assert.Null(JObject.Parse(json)["elementKind"]);

        Assert.Null(CatnipJson.Deserialize<SidecarField>(json).ElementKind);
    }

    [Fact]
    public void ComponentRefResolvesToComponentById()
    {
        var sidecar = new SidecarManifest
        {
            Components = new List<SidecarComponent>
            {
                new SidecarComponent
                {
                    Id = "c-1",
                    GameObjectPath = "ModuleRoot/Button",
                    TypeName = "ExampleMod.ButtonScript, ExampleMod",
                },
                new SidecarComponent
                {
                    Id = "c-2",
                    GameObjectPath = "ModuleRoot/Button",
                    TypeName = "ExampleMod.ButtonScript, ExampleMod",
                    Fields = new List<SidecarField>
                    {
                        new SidecarField
                        {
                            Name = "sibling",
                            Kind = SidecarFieldKind.ComponentRef,
                            Value = JObject.FromObject(new SidecarComponentRef { ComponentId = "c-1" }),
                        },
                    },
                },
            },
        };

        var back = CatnipJson.Deserialize<SidecarManifest>(CatnipJson.Serialize(sidecar));

        // Two same-type components on the same GameObject: only the id distinguishes them.
        Assert.Equal(new[] { "c-1", "c-2" }, back.Components.Select(c => c.Id));

        var reference = back.Components[1].Fields[0].Value!.ToObject<SidecarComponentRef>();
        Assert.Equal("c-1", reference!.ComponentId);
        Assert.Same(back.Components[0], Assert.Single(back.Components, c => c.Id == reference.ComponentId));
    }

    [Fact]
    public void EnabledDefaultsToTrueAndRoundTrips()
    {
        Assert.True(new SidecarComponent().Enabled);

        // Absent from the document => still true, not default(bool).
        var fromEmpty = CatnipJson.Deserialize<SidecarComponent>("{\"id\":\"c-1\"}");
        Assert.True(fromEmpty.Enabled);

        var disabled = new SidecarComponent { Id = "c-1", GameObjectPath = "ModuleRoot", TypeName = "T", Enabled = false };
        Assert.False(CatnipJson.Deserialize<SidecarComponent>(CatnipJson.Serialize(disabled)).Enabled);

        var enabled = new SidecarComponent { Id = "c-2", GameObjectPath = "ModuleRoot", TypeName = "T" };
        Assert.True(CatnipJson.Deserialize<SidecarComponent>(CatnipJson.Serialize(enabled)).Enabled);
    }

    [Fact]
    public void KindSerializesAsCamelCaseStringWithoutCatnipJsonSettings()
    {
        // The enum-level [JsonConverter] means the discriminator is camelCase even for a
        // consumer using bare JsonConvert rather than CatnipJson.Settings.
        Assert.Equal("\"assetRef\"", JsonConvert.SerializeObject(SidecarFieldKind.AssetRef));
        Assert.Equal("\"componentRef\"", JsonConvert.SerializeObject(SidecarFieldKind.ComponentRef));
        Assert.Equal("\"null\"", JsonConvert.SerializeObject(SidecarFieldKind.Null));
        Assert.Equal(SidecarFieldKind.ObjectPath, JsonConvert.DeserializeObject<SidecarFieldKind>("\"objectPath\""));
    }

    [Fact]
    public void NullIsTheFirstEnumMemberSoDefaultKindMeansNoValue()
    {
        Assert.Equal(SidecarFieldKind.Null, default(SidecarFieldKind));
        Assert.Equal(SidecarFieldKind.Null, new SidecarField().Kind);
    }
}

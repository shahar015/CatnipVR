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

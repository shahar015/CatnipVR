using Catnip.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Catnip.Core.Tests;

public class CatnipJsonTests
{
    /// <summary>
    /// The cap must be ASSIGNED, not inherited. Newtonsoft 13.0.1+ defaults MaxDepth to 64, but
    /// Catnip.Core is netstandard2.0 and loads into the Unity editor and MelonLoader, where the
    /// Newtonsoft assembly comes from the HOST and may be an older build whose default is
    /// unlimited. So "the value is 64 here" proves nothing; "we set it ourselves" is the property
    /// that survives onto the other runtime, and this test fails if the assignment is removed.
    /// </summary>
    [Fact]
    public void SettingsPinAnExplicitMaxDepth()
    {
        Assert.Equal(64, CatnipJson.MaxDepth);

        // Deliberately NOT Settings.MaxDepth: that getter substitutes Newtonsoft's own default
        // and returns 64 whether or not anyone assigned it, so asserting on it is vacuous. The
        // serializer built from the settings does distinguish -- it receives MaxDepth only when
        // the settings actually carry an assignment, and is null otherwise.
        Assert.Equal(CatnipJson.MaxDepth, JsonSerializer.Create(CatnipJson.Settings).MaxDepth);

        // Pins the contrast the assertion above relies on, so a Newtonsoft upgrade that changed
        // this propagation rule fails loudly here rather than quietly making the check vacuous.
        Assert.Null(JsonSerializer.Create(new JsonSerializerSettings()).MaxDepth);
    }

    /// <summary>
    /// SidecarField.Value is an arbitrary attacker-controlled JToken out of a downloaded .catmod.
    /// Unbounded recursion while parsing it is a StackOverflowException, which cannot be caught
    /// and takes the game process down; a JsonReaderException is a bad package the caller reports.
    /// <para>
    /// Note this passes with or without the explicit setting on the Newtonsoft 13.0.3 the test
    /// project resolves, since that version already defaults to 64. It documents the guarantee;
    /// <see cref="SettingsPinAnExplicitMaxDepth"/> is the assertion that actually fails if the
    /// setting is removed, and it is the one that matters for the older host-supplied Newtonsoft
    /// this cannot be exercised against from here.
    /// </para>
    /// </summary>
    [Fact]
    public void RejectsDocumentNestedPastTheCap()
    {
        var json = SidecarWithNestedValue(500);

        var ex = Assert.Throws<JsonReaderException>(() => CatnipJson.Deserialize<SidecarManifest>(json));
        Assert.Contains("depth", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AcceptsDocumentNestedUnderTheCap()
    {
        // 50 array levels plus the handful of object levels above "value" stays inside 64.
        var sidecar = CatnipJson.Deserialize<SidecarManifest>(SidecarWithNestedValue(50));

        var value = Assert.Single(Assert.Single(sidecar!.Components).Fields).Value;
        Assert.Equal(JTokenType.Array, value!.Type);
    }

    /// <summary>A sidecar of arbitrary nesting: {"components":[{"fields":[{"value":[[[...]]]}]}]}.</summary>
    private static string SidecarWithNestedValue(int depth)
    {
        return "{\"schemaVersion\":1,\"components\":[{\"id\":\"c-1\",\"gameObjectPath\":\"R\","
               + "\"typeName\":\"T\",\"fields\":[{\"name\":\"deep\",\"kind\":\"array\",\"value\":"
               + new string('[', depth) + new string(']', depth)
               + "}]}]}";
    }
}

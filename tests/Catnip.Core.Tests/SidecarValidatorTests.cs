using Catnip.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Catnip.Core.Tests;

/// <summary>
/// The sidecar is replayed by the bridge inside IL2CPP on the headset, where a dangling reference
/// or a duplicate id surfaces as an opaque runtime failure in the worst place to debug. These
/// checks move that failure to pack/install time, on the PC, with a named reason -- the same job
/// <see cref="ManifestValidator"/> does for the manifest.
/// </summary>
public class SidecarValidatorTests
{
    private static SidecarComponent Component(string? id, string? type = "Mod.T, Mod", string? path = "Root")
        => new SidecarComponent { Id = id, TypeName = type, GameObjectPath = path };

    [Fact]
    public void EmptySidecarHasNoErrors()
    {
        Assert.Empty(SidecarValidator.Validate(new SidecarManifest()));
    }

    [Fact]
    public void NullSidecarReportsMissing()
    {
        var errors = SidecarValidator.Validate(null);
        Assert.Contains(errors, e => e.Contains("missing or unparseable"));
    }

    [Fact]
    public void WrongSchemaVersionReported()
    {
        var errors = SidecarValidator.Validate(new SidecarManifest { SchemaVersion = 2 });
        Assert.Contains(errors, e => e.Contains("schemaVersion"));
    }

    [Fact]
    public void ComponentWithEmptyIdReportedByIndex()
    {
        var sidecar = new SidecarManifest { Components = { Component(id: null) } };
        var errors = SidecarValidator.Validate(sidecar);
        // No id to name it by, so the position must locate it.
        Assert.Contains(errors, e => e.Contains("[0]") && e.Contains("id"));
    }

    [Fact]
    public void DuplicateComponentIdsReported()
    {
        var sidecar = new SidecarManifest { Components = { Component("c-1"), Component("c-1") } };
        var errors = SidecarValidator.Validate(sidecar);
        Assert.Contains(errors, e => e.Contains("duplicate component id") && e.Contains("c-1"));
    }

    [Fact]
    public void ComponentWithEmptyTypeNameReported()
    {
        var sidecar = new SidecarManifest { Components = { Component("c-1", type: "  ") } };
        var errors = SidecarValidator.Validate(sidecar);
        Assert.Contains(errors, e => e.Contains("c-1") && e.Contains("typeName"));
    }

    [Fact]
    public void ComponentWithNullGameObjectPathReported()
    {
        var sidecar = new SidecarManifest { Components = { Component("c-1", path: null) } };
        var errors = SidecarValidator.Validate(sidecar);
        Assert.Contains(errors, e => e.Contains("c-1") && e.Contains("gameObjectPath"));
    }

    /// <summary>The prefab root has an empty path; that is legal, not a missing value.</summary>
    [Fact]
    public void EmptyGameObjectPathIsAllowedAsRoot()
    {
        var sidecar = new SidecarManifest { Components = { Component("c-1", path: "") } };
        Assert.DoesNotContain(SidecarValidator.Validate(sidecar), e => e.Contains("gameObjectPath"));
    }

    [Fact]
    public void FieldWithEmptyNameReported()
    {
        var c = Component("c-1");
        c.Fields.Add(new SidecarField { Name = "", Kind = SidecarFieldKind.Number, Value = new JValue(1) });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { c } });
        Assert.Contains(errors, e => e.Contains("c-1") && e.Contains("name"));
    }

    [Fact]
    public void ArrayFieldWithoutElementKindReported()
    {
        var c = Component("c-1");
        c.Fields.Add(new SidecarField { Name = "xs", Kind = SidecarFieldKind.Array, Value = new JArray(1, 2) });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { c } });
        Assert.Contains(errors, e => e.Contains("xs") && e.Contains("elementKind"));
    }

    [Fact]
    public void ElementKindOnNonArrayFieldReported()
    {
        var c = Component("c-1");
        c.Fields.Add(new SidecarField
        {
            Name = "n", Kind = SidecarFieldKind.Number,
            ElementKind = SidecarFieldKind.Number, Value = new JValue(1),
        });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { c } });
        Assert.Contains(errors, e => e.Contains("n") && e.Contains("elementKind"));
    }

    [Fact]
    public void NestedArrayElementKindRejected()
    {
        var c = Component("c-1");
        c.Fields.Add(new SidecarField
        {
            Name = "grid", Kind = SidecarFieldKind.Array,
            ElementKind = SidecarFieldKind.Array, Value = new JArray(),
        });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { c } });
        Assert.Contains(errors, e => e.Contains("grid") && e.Contains("elementKind"));
    }

    [Fact]
    public void ComponentRefToUnknownIdReported()
    {
        var c = Component("c-1");
        c.Fields.Add(new SidecarField
        {
            Name = "sibling", Kind = SidecarFieldKind.ComponentRef,
            Value = JObject.FromObject(new SidecarComponentRef { ComponentId = "c-missing" }),
        });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { c } });
        Assert.Contains(errors, e => e.Contains("sibling") && e.Contains("unknown component id")
                                     && e.Contains("c-missing"));
    }

    [Fact]
    public void ComponentRefToKnownIdIsValid()
    {
        var target = Component("c-1");
        var referrer = Component("c-2");
        referrer.Fields.Add(new SidecarField
        {
            Name = "sibling", Kind = SidecarFieldKind.ComponentRef,
            Value = JObject.FromObject(new SidecarComponentRef { ComponentId = "c-1" }),
        });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { target, referrer } });
        Assert.Empty(errors);
    }

    [Fact]
    public void MalformedComponentRefValueReported()
    {
        var c = Component("c-1");
        // A componentRef whose value is a bare string, not the {componentId} object shape.
        c.Fields.Add(new SidecarField
        {
            Name = "sibling", Kind = SidecarFieldKind.ComponentRef, Value = new JValue("c-1"),
        });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { c } });
        Assert.Contains(errors, e => e.Contains("sibling") && e.Contains("componentRef"));
    }

    [Fact]
    public void ArrayOfComponentRefValidatesEachElement()
    {
        var target = Component("c-1");
        var referrer = Component("c-2");
        referrer.Fields.Add(new SidecarField
        {
            Name = "siblings", Kind = SidecarFieldKind.Array, ElementKind = SidecarFieldKind.ComponentRef,
            Value = new JArray(
                JObject.FromObject(new SidecarComponentRef { ComponentId = "c-1" }),
                JObject.FromObject(new SidecarComponentRef { ComponentId = "c-nope" })),
        });
        var errors = SidecarValidator.Validate(new SidecarManifest { Components = { target, referrer } });
        Assert.Contains(errors, e => e.Contains("siblings") && e.Contains("c-nope"));
        Assert.DoesNotContain(errors, e => e.Contains("c-1"));
    }

    [Fact]
    public void WellFormedSidecarHasNoErrors()
    {
        var target = Component("c-1");
        var referrer = Component("c-2", path: "Root/Child");
        referrer.Fields.Add(new SidecarField { Name = "count", Kind = SidecarFieldKind.Number, Value = new JValue(3) });
        referrer.Fields.Add(new SidecarField
        {
            Name = "paths", Kind = SidecarFieldKind.Array, ElementKind = SidecarFieldKind.ObjectPath,
            Value = new JArray("Root/A", "Root/B"),
        });
        referrer.Fields.Add(new SidecarField
        {
            Name = "sibling", Kind = SidecarFieldKind.ComponentRef,
            Value = JObject.FromObject(new SidecarComponentRef { ComponentId = "c-1" }),
        });
        Assert.Empty(SidecarValidator.Validate(new SidecarManifest { Components = { target, referrer } }));
    }
}

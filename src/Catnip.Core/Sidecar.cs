using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using Newtonsoft.Json.Linq;

namespace Catnip.Core
{
    /// <summary>
    /// How a stripped MonoBehaviour field's value is encoded, and how the runtime bridge
    /// should resolve it when reattaching. This is a wire format: StringEnumConverter throws
    /// on an unrecognized name, so a bridge cannot read a document written by a newer
    /// converter that introduced a member. Add members at the end; never reorder or rename.
    /// <see cref="Null"/> must stay first so a default-initialized Kind means "no value".
    /// </summary>
    [JsonConverter(typeof(StringEnumConverter), typeof(CamelCaseNamingStrategy))]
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

        /// <summary>
        /// A nested [Serializable] value (Vector3, Color, Rect, Bounds, a custom settings
        /// class) encoded as a JSON object of its own fields.
        /// </summary>
        Object,
    }

    /// <summary>
    /// Canonical payload for a <see cref="SidecarFieldKind.ComponentRef"/> field's value.
    /// Carried as a JToken on <see cref="SidecarField.Value"/>; use JObject.FromObject to
    /// write it and ToObject&lt;SidecarComponentRef&gt;() to read it, so the converter and
    /// the bridge cannot drift on the shape.
    /// </summary>
    public sealed class SidecarComponentRef
    {
        /// <summary>Matches <see cref="SidecarComponent.Id"/> of the referenced component.</summary>
        [JsonProperty("componentId")] public string ComponentId { get; set; }
    }

    public sealed class SidecarField
    {
        [JsonProperty("name")] public string Name { get; set; }

        /// <summary>Authoritative discriminator for how <see cref="Value"/> is encoded.</summary>
        [JsonProperty("kind")] public SidecarFieldKind Kind { get; set; }

        /// <summary>
        /// For <see cref="SidecarFieldKind.Array"/> fields, how each element is encoded --
        /// without it, an array of strings is ambiguous between plain strings, object paths
        /// and asset refs. Null (omitted) for non-array fields.
        /// </summary>
        [JsonProperty("elementKind", NullValueHandling = NullValueHandling.Ignore)]
        public SidecarFieldKind? ElementKind { get; set; }

        /// <summary>
        /// The encoded value. Include is scoped here deliberately: CatnipJson.Settings uses
        /// NullValueHandling.Ignore, which would otherwise skip populating this property from
        /// an explicit JSON null, so a Null-kind field would load as a CLR null instead of a
        /// JTokenType.Null token.
        /// </summary>
        [JsonProperty("value", NullValueHandling = NullValueHandling.Include)] public JToken Value { get; set; }
    }

    public sealed class SidecarComponent
    {
        /// <summary>
        /// Stable per-component identifier assigned by the converter. Required to address one
        /// of several same-type components on a GameObject, and to disambiguate sibling
        /// GameObjects that share a name -- GameObjectPath alone is not unique.
        /// </summary>
        [JsonProperty("id")] public string Id { get; set; }

        [JsonProperty("gameObjectPath")] public string GameObjectPath { get; set; }
        [JsonProperty("typeName")] public string TypeName { get; set; }

        /// <summary>Enabled state of the original MonoBehaviour, so a disabled component does not reattach enabled.</summary>
        [JsonProperty("enabled")] public bool Enabled { get; set; } = true;

        [JsonProperty("fields")] public List<SidecarField> Fields { get; set; } = new List<SidecarField>();
    }

    public sealed class SidecarManifest
    {
        [JsonProperty("schemaVersion")] public int SchemaVersion { get; set; } = 1;
        [JsonProperty("components")] public List<SidecarComponent> Components { get; set; } = new List<SidecarComponent>();
    }
}

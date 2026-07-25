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
        [JsonProperty("value", NullValueHandling = NullValueHandling.Include)] public JToken Value { get; set; }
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

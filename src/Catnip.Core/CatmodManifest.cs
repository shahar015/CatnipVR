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

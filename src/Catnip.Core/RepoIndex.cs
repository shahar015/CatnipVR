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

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

        /// <summary>
        /// Mod ids this package requires, copied from the manifest. Present in the index so the
        /// browser installer can resolve -- or merely display -- a dependency chain without first
        /// downloading every .catmod to read its manifest.
        /// </summary>
        [JsonProperty("dependencies")] public List<string> Dependencies { get; set; } = new List<string>();

        [JsonProperty("manualUrl")] public string ManualUrl { get; set; }
        [JsonProperty("downloadUrl")] public string DownloadUrl { get; set; }
        [JsonProperty("sha256")] public string Sha256 { get; set; }
        [JsonProperty("fileSizeBytes")] public long FileSizeBytes { get; set; }

        /// <summary>
        /// Whether the package carries cover.png. A boolean rather than a URL: the cover lives
        /// inside the archive and this branch publishes no extracted assets, so the flag is what
        /// lets a mod list decide whether a thumbnail exists at all without a full download.
        /// </summary>
        [JsonProperty("hasCover")] public bool HasCover { get; set; }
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
            if (catmodFilePaths == null) throw new ArgumentNullException("catmodFilePaths");
            if (baseUrl == null) throw new ArgumentNullException("baseUrl");

            var trimmedBase = baseUrl.TrimEnd('/');
            // A blank base ("", "   ", "/") would silently produce root-relative download URLs
            // like "/alpha-mod.catmod". The browser installer resolves those against whatever
            // origin it happens to be served from, so a published index would appear well-formed
            // and fetch the wrong host -- worth rejecting at the point the mistake is made.
            if (trimmedBase.Trim().Length == 0)
                throw new ArgumentException("baseUrl must be a non-empty base URL", "baseUrl");
            var entries = new List<RepoIndexEntry>();
            var seenIds = new HashSet<string>();
            // File names, not just ids: downloadUrl is built from the file's base name, so two
            // packages with distinct ids but the same name in different source directories would
            // publish two entries pointing at one URL. The installer would then fetch the same
            // bytes for both and fail the sha256 check on a user's headset -- a build-time mistake
            // surfacing at the worst possible moment. Folded case-insensitively for the same
            // reason the archive's entry-name check is: these names become URL path segments and
            // land on case-insensitive filesystems, where one silently overwrites the other.
            var seenFileNames = new Dictionary<string, FileNameOwner>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in catmodFilePaths)
            {
                CatmodPackage pkg;
                try
                {
                    pkg = CatmodPackage.Read(path);
                }
                catch (CatmodFormatException ex)
                {
                    // Message format is load-bearing: the CLI prints it verbatim. The original is
                    // carried as the inner exception so the structured Errors list survives for
                    // debugging rather than being flattened into a string and discarded.
                    throw new InvalidOperationException(
                        Path.GetFileName(path) + ": " + string.Join("; ", ex.Errors), ex);
                }

                if (!seenIds.Add(pkg.Manifest.Id))
                    throw new InvalidOperationException(
                        "duplicate mod id \"" + pkg.Manifest.Id + "\" (" + Path.GetFileName(path) + ")");

                var fileName = Path.GetFileName(path);
                FileNameOwner previous;
                if (seenFileNames.TryGetValue(fileName, out previous))
                    throw new InvalidOperationException(
                        "duplicate file name \"" + fileName + "\" (mod \"" + pkg.Manifest.Id
                        + "\") collides with \"" + previous.FileName + "\" (mod \"" + previous.ModId
                        + "\"): both would resolve to the same download URL");
                seenFileNames.Add(fileName, new FileNameOwner(fileName, pkg.Manifest.Id));

                entries.Add(new RepoIndexEntry
                {
                    Id = pkg.Manifest.Id,
                    Name = pkg.Manifest.Name,
                    Version = pkg.Manifest.Version,
                    Author = pkg.Manifest.Author,
                    ModuleType = pkg.Manifest.ModuleType,
                    GameVersions = pkg.Manifest.GameVersions,
                    // Coalesced because ManifestValidator permits a null dependencies list, and a
                    // null here would be dropped entirely by NullValueHandling.Ignore -- the
                    // installer would see the key missing on some mods and present on others.
                    // gameVersions needs no such guard: validation already rejects a null one.
                    Dependencies = pkg.Manifest.Dependencies ?? new List<string>(),
                    ManualUrl = pkg.Manifest.ManualUrl,
                    DownloadUrl = trimmedBase + "/" + EscapeSegment(fileName),
                    Sha256 = pkg.Sha256Hex,
                    FileSizeBytes = pkg.FileSizeBytes,
                    HasCover = pkg.HasCover,
                });
            }

            return new RepoIndex
            {
                GeneratedAtUtc = generatedAtUtcIso,
                Mods = entries.OrderBy(e => e.Id, StringComparer.Ordinal).ToList(),
            };
        }

        /// <summary>
        /// Percent-encodes one path segment of the download URL.
        /// <para>
        /// EscapeDataString, not EscapeUriString: the latter is meant for a whole URI and leaves
        /// the reserved delimiters (?, #, /, &amp;) intact, so a file name containing one would
        /// silently split into a query, fragment or extra path segment -- and it is obsolete on
        /// modern .NET (SYSLIB0013). EscapeDataString escapes everything outside the RFC 3986
        /// unreserved set, which is exactly right inside a single segment: a space becomes %20,
        /// while plain [a-z0-9-] names and the ".catmod" dot pass through byte-identical, so the
        /// URLs this repo already publishes do not change.
        /// </para>
        /// Only the file name is escaped. The base URL arrives from the caller already formed and
        /// carries its own scheme, host and path delimiters; escaping it would mangle them.
        /// </summary>
        private static string EscapeSegment(string fileName)
        {
            return Uri.EscapeDataString(fileName);
        }

        /// <summary>Which mod claimed a given download file name, for the collision message.</summary>
        private sealed class FileNameOwner
        {
            public string FileName { get; private set; }
            public string ModId { get; private set; }

            public FileNameOwner(string fileName, string modId)
            {
                FileName = fileName;
                ModId = modId;
            }
        }
    }
}

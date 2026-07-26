using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace Catnip.Core
{
    public sealed class CatmodFormatException : Exception
    {
        public IReadOnlyList<string> Errors { get; }

        public CatmodFormatException(IReadOnlyList<string> errors)
            : base("Invalid .catmod package: " + string.Join("; ", errors))
        {
            Errors = errors;
        }
    }

    public sealed class CatmodPackage
    {
        public const string EntryManifest = "manifest.json";
        public const string EntryBundle = "module.bundle";
        public const string EntryDll = "Module.dll";
        public const string EntrySidecar = "sidecar.json";
        public const string EntryCover = "cover.png";

        private static readonly string[] RequiredEntries = { EntryManifest, EntryBundle, EntryDll, EntrySidecar };

        /// <summary>
        /// The complete set of names a .catmod may contain -- the four required entries plus the
        /// optional cover. Anything else is rejected by <see cref="Validate"/>.
        /// <para>
        /// This is the format's security boundary, not a tidiness rule. A .catmod arrives as an
        /// internet download and is extracted onto a user's headset, so an archive that also
        /// carries "../../../../data/local/tmp/evil.so", "extra/nested/payload.dll" or a bare
        /// "libmalice.so" must not validate. Enforcing an exact allowlist here makes "only these
        /// five files exist" a property of the format rather than a rule every future extractor
        /// has to remember, and it rejects every traversal-shaped and nested name for free.
        /// Ordinal comparison: the case-insensitive collision check above already rejects
        /// "MANIFEST.JSON" alongside "manifest.json", and a lone "MANIFEST.JSON" is not one of
        /// these five names.
        /// </para>
        /// </summary>
        private static readonly string[] AllowedEntries =
            { EntryManifest, EntryBundle, EntryDll, EntrySidecar, EntryCover };

        /// <summary>
        /// Upper bound on a JSON entry's decompressed size. Real manifests and sidecars are
        /// kilobytes; the cap stops a highly compressible entry from exhausting memory when
        /// Validate is pointed at an untrusted download.
        /// </summary>
        public const int MaxJsonEntryBytes = 1024 * 1024;

        /// <summary>The only sidecar schemaVersion this build can interpret.</summary>
        public const int SidecarSchemaVersion = 1;

        public CatmodManifest Manifest { get; private set; }
        public SidecarManifest Sidecar { get; private set; }
        public bool HasCover { get; private set; }
        public string FilePath { get; private set; }
        public long FileSizeBytes { get; private set; }
        public string Sha256Hex { get; private set; }

        private CatmodPackage() { }

        public static CatmodManifest Pack(string sourceDirectory, string outputFilePath)
        {
            var errors = new List<string>();

            // Guarded up front so a null argument surfaces as the documented failure type. Without
            // these, Path.Combine throws a raw ArgumentNullException past every caller that catches
            // CatmodFormatException (the Unity-editor converter passes a computed path), and a null
            // outputFilePath got far enough to write a complete archive named ".tmp-<guid>" into the
            // process's current working directory before failing and cleaning up.
            if (sourceDirectory == null) errors.Add("sourceDirectory: must not be null");
            if (outputFilePath == null) errors.Add("outputFilePath: must not be null");
            if (errors.Count > 0)
                throw new CatmodFormatException(errors);

            foreach (var entry in RequiredEntries)
                if (!File.Exists(Path.Combine(sourceDirectory, entry)))
                    errors.Add("missing required file: " + entry);

            CatmodManifest manifest = null;
            var manifestPath = Path.Combine(sourceDirectory, EntryManifest);
            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = CatnipJson.Deserialize<CatmodManifest>(File.ReadAllText(manifestPath));
                    // A file containing the literal "null" deserializes to null without throwing.
                    // Without this the manifest would skip validation entirely and Pack would
                    // write a package and return null from a non-nullable contract.
                    if (manifest == null) errors.Add("manifest.json: empty");
                }
                catch (Exception ex)
                {
                    errors.Add("manifest.json: unparseable (" + ex.Message + ")");
                }
                if (manifest != null)
                    errors.AddRange(ManifestValidator.Validate(manifest));
            }

            var sidecarPath = Path.Combine(sourceDirectory, EntrySidecar);
            if (File.Exists(sidecarPath))
            {
                try
                {
                    var sidecar = CatnipJson.Deserialize<SidecarManifest>(File.ReadAllText(sidecarPath));
                    if (sidecar == null) errors.Add("sidecar.json: empty");
                    else errors.AddRange(SidecarValidator.Validate(sidecar));
                }
                catch (Exception ex)
                {
                    errors.Add("sidecar.json: unparseable (" + ex.Message + ")");
                }
            }

            if (errors.Count > 0)
                throw new CatmodFormatException(errors);

            // Build into a sibling temp file and move onto the final path only once the archive
            // is complete. Writing in place would leave a truncated-but-well-formed zip behind if
            // a source file vanished mid-pack: ZipArchive.Dispose still writes a central directory
            // while unwinding, producing a readable package that is missing required entries.
            var tempPath = outputFilePath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var entry in RequiredEntries)
                        zip.CreateEntryFromFile(Path.Combine(sourceDirectory, entry), entry);
                    var coverPath = Path.Combine(sourceDirectory, EntryCover);
                    if (File.Exists(coverPath))
                        zip.CreateEntryFromFile(coverPath, EntryCover);
                }

                if (File.Exists(outputFilePath))
                    File.Delete(outputFilePath);
                File.Move(tempPath, outputFilePath);
            }
            catch (IOException ex)
            {
                // Covers DirectoryNotFoundException (missing output directory) and a source file
                // becoming unreadable mid-pack, so the caller sees the documented failure type.
                TryDelete(tempPath);
                throw new CatmodFormatException(new List<string> { "cannot write package: " + ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                TryDelete(tempPath);
                throw new CatmodFormatException(new List<string> { "cannot write package: " + ex.Message });
            }
            catch (ArgumentException ex)
            {
                // Malformed output path (null character, reserved name, empty segment). Surfaces
                // as the documented failure type rather than a raw throw through a public API.
                TryDelete(tempPath);
                throw new CatmodFormatException(new List<string> { "cannot write package: " + ex.Message });
            }
            catch (NotSupportedException ex)
            {
                TryDelete(tempPath);
                throw new CatmodFormatException(new List<string> { "cannot write package: " + ex.Message });
            }
            return manifest;
        }

        public static IReadOnlyList<string> Validate(string filePath)
        {
            var errors = new List<string>();
            ReadInternal(filePath, errors);
            return errors;
        }

        public static CatmodPackage Read(string filePath)
        {
            var errors = new List<string>();
            var pkg = ReadInternal(filePath, errors);
            // Defensive: never throw with an empty Errors list, which a caller would render as a
            // blank reason. Every failure path in ReadInternal records an error, so this is
            // unreachable today -- it exists so a future path that forgets cannot go silent.
            if (pkg == null && errors.Count == 0)
                errors.Add("package could not be read (no specific error reported)");
            if (errors.Count > 0 || pkg == null)
                throw new CatmodFormatException(errors);
            return pkg;
        }

        /// <summary>
        /// Validates <paramref name="filePath"/> in full, then explodes its allowlisted entries into
        /// <paramref name="targetDirectory"/> under their canonical names -- the step that lands a
        /// mod folder on the headset for the game's own loader to read.
        /// <para>
        /// Extraction walks <see cref="AllowedEntries"/> and pulls each by name with
        /// <c>GetEntry</c>; it never enumerates <c>zip.Entries</c> and never uses an entry's stored
        /// path as a destination. So no archive-controlled name -- "../../evil.so", a nested
        /// "a/b.dll", an absolute path -- can steer a write, because the only destinations that
        /// exist are <c>Path.Combine(targetDirectory, &lt;one of five constants&gt;)</c>. Validation
        /// (which already rejects those names via the allowlist) runs to completion first, so a
        /// tampered package writes nothing at all rather than depositing its good files and skipping
        /// the bad one. Throws <see cref="CatmodFormatException"/> if the package is invalid, exactly
        /// as <see cref="Read"/> does.
        /// </para>
        /// <para>
        /// Not atomic across files: validation-before-write removes the "bad package" partial case,
        /// but an I/O fault mid-write (disk full, revoked permission) can leave a subset on disk. A
        /// reinstall re-extracts over it (see the overwrite behaviour), so the caller's recovery is
        /// to retry rather than to trust a half-populated folder.
        /// </para>
        /// </summary>
        public static CatmodPackage Extract(string filePath, string targetDirectory)
        {
            var errors = new List<string>();
            // Guarded up front, mirroring Pack: a null destination is the caller's bug, surfaced as
            // the documented failure type rather than a raw throw from Path.Combine deep inside.
            if (targetDirectory == null)
            {
                errors.Add("targetDirectory: must not be null");
                throw new CatmodFormatException(errors);
            }

            var pkg = ReadInternal(filePath, errors, targetDirectory);
            if (pkg == null && errors.Count == 0)
                errors.Add("package could not be extracted (no specific error reported)");
            if (errors.Count > 0 || pkg == null)
                throw new CatmodFormatException(errors);
            return pkg;
        }

        private static CatmodPackage ReadInternal(string filePath, List<string> errors, string extractTo = null)
        {
            if (!File.Exists(filePath))
            {
                errors.Add("file not found: " + filePath);
                return null;
            }

            try
            {
                using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                {
                    CatmodManifest manifest;
                    SidecarManifest sidecar;
                    bool hasCover;

                    // leaveOpen: the same handle is reused below to hash exactly the bytes that
                    // were just validated, and to avoid reopening the file twice more.
                    using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                    {
                        // Two distinct hazards, reported separately.
                        //  - Exact duplicates: a zip may legally carry two entries with the same
                        //    name. GetEntry returns the first while a typical extract-all loop
                        //    lets the last one win, so a package could validate on one payload
                        //    and deploy another.
                        //  - Case-insensitive collisions: "Module.dll" and "module.dll" are
                        //    distinct per the zip spec but the same file once extracted onto
                        //    Windows or macOS, where one silently overwrites the other.
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        var folded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var e in zip.Entries)
                        {
                            if (!seen.Add(e.FullName))
                            {
                                errors.Add("duplicate entry: " + e.FullName);
                                continue;
                            }
                            string collidesWith;
                            if (folded.TryGetValue(e.FullName, out collidesWith))
                                errors.Add("entry names differ only by case: \"" + collidesWith
                                           + "\" and \"" + e.FullName + "\"");
                            else
                                folded.Add(e.FullName, e.FullName);

                            // Closed allowlist, not just "the required entries are present": see
                            // AllowedEntries. Checking only presence let a package smuggle any
                            // number of extra payloads past Validate.
                            if (Array.IndexOf(AllowedEntries, e.FullName) < 0)
                                errors.Add("unexpected entry: \"" + e.FullName
                                           + "\" (a .catmod may contain only "
                                           + string.Join(", ", AllowedEntries) + ")");
                        }

                        foreach (var required in RequiredEntries)
                            if (zip.GetEntry(required) == null)
                                errors.Add("missing required entry: " + required);
                        if (errors.Count > 0)
                            return null;

                        manifest = DeserializeEntry<CatmodManifest>(zip, EntryManifest, errors);
                        sidecar = ReadSidecar(zip, errors);
                        if (manifest != null)
                            errors.AddRange(ManifestValidator.Validate(manifest));
                        if (sidecar != null)
                            errors.AddRange(SidecarValidator.Validate(sidecar));
                        if (errors.Count > 0)
                            return null;

                        hasCover = zip.GetEntry(EntryCover) != null;

                        // Extract only once the package is fully valid, and only from this same
                        // open archive -- the entry set we just validated is the entry set we
                        // write, with no reopen in between for the file to change underneath us
                        // (the same single-handle discipline the hash below relies on).
                        if (extractTo != null && !ExtractEntries(zip, extractTo, errors))
                            return null;
                    }

                    stream.Position = 0;
                    return new CatmodPackage
                    {
                        Manifest = manifest,
                        Sidecar = sidecar,
                        HasCover = hasCover,
                        FilePath = filePath,
                        FileSizeBytes = stream.Length,
                        Sha256Hex = ComputeSha256(stream),
                    };
                }
            }
            catch (InvalidDataException)
            {
                // Malformed archive -- kept distinct from the I/O failures below, since
                // "the bytes are wrong" and "we could not read the bytes" need different fixes.
                errors.Add("not a valid zip archive");
                return null;
            }
            catch (IOException ex)
            {
                errors.Add("cannot read file: " + ex.Message);
                return null;
            }
            catch (UnauthorizedAccessException ex)
            {
                errors.Add("cannot read file: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Writes each present allowlisted entry to <paramref name="targetDirectory"/> under its own
        /// name. Iterates the <see cref="AllowedEntries"/> constants (not <c>zip.Entries</c>) so the
        /// destination is always a fixed, known filename -- see <see cref="Extract"/> for why that
        /// is the security boundary. Returns false and records a "cannot extract" error on any I/O
        /// fault, so a filesystem failure surfaces as the documented type rather than escaping.
        /// </summary>
        private static bool ExtractEntries(ZipArchive zip, string targetDirectory, List<string> errors)
        {
            try
            {
                Directory.CreateDirectory(targetDirectory);
                foreach (var name in AllowedEntries)
                {
                    var entry = zip.GetEntry(name);
                    if (entry == null) continue; // only the optional cover is ever absent here
                    entry.ExtractToFile(Path.Combine(targetDirectory, name), true);
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                                       || ex is ArgumentException || ex is NotSupportedException)
            {
                errors.Add("cannot extract: " + ex.Message);
                return false;
            }
        }

        private static T DeserializeEntry<T>(ZipArchive zip, string entryName, List<string> errors) where T : class
        {
            string json;
            if (!TryReadEntryJson(zip, entryName, errors, out json))
                return null;
            return ParseJson<T>(json, entryName, errors);
        }

        /// <summary>
        /// Reads sidecar.json, checking its declared schemaVersion <em>before</em> binding the
        /// document to <see cref="SidecarManifest"/>.
        /// <para>
        /// The order is the whole point. <see cref="SidecarFieldKind"/> is a deliberately closed
        /// enum whose converter throws on a member it does not recognise, so a sidecar written by
        /// a newer converter fails to deserialize at all -- checking schemaVersion on the parsed
        /// object would only ever see documents that already parsed, making the field inert. The
        /// probe binds the version alone (unknown JSON properties are skipped, never converted),
        /// so the user gets "this package needs a newer Catnip" rather than
        /// 'sidecar.json: unparseable (Error converting value "quaternion" ...)'.
        /// </para>
        /// </summary>
        private static SidecarManifest ReadSidecar(ZipArchive zip, List<string> errors)
        {
            string json;
            if (!TryReadEntryJson(zip, EntrySidecar, errors, out json))
                return null;

            long declared;
            if (TryGetDeclaredSidecarSchemaVersion(json, out declared)
                && declared != SidecarSchemaVersion)
            {
                errors.Add(EntrySidecar + ": schemaVersion " + declared
                           + " is not supported (this build reads " + SidecarSchemaVersion
                           + "); the package needs a newer version of Catnip");
                return null;
            }

            return ParseJson<SidecarManifest>(json, EntrySidecar, errors);
        }

        /// <summary>
        /// Binds only sidecar.json's schemaVersion. Returns false when the value is absent, not a
        /// number, or the document does not bind at all -- in every one of those cases the caller
        /// falls through to the strict parse so the existing "empty"/"unparseable" errors stand.
        /// </summary>
        private static bool TryGetDeclaredSidecarSchemaVersion(string json, out long version)
        {
            version = SidecarSchemaVersion;
            try
            {
                // Deserialized through CatnipJson so the MaxDepth cap applies to this read too.
                var probe = CatnipJson.Deserialize<SidecarVersionProbe>(json);
                if (probe == null) return false;
                version = probe.SchemaVersion;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Just enough of sidecar.json to read its declared version. Newtonsoft skips JSON
        /// properties with no matching member instead of converting their values, so this binds
        /// cleanly even when "components" contains a field kind this build cannot represent.
        /// The default mirrors <see cref="SidecarManifest.SchemaVersion"/>, so a document that
        /// omits the property is treated as version 1 by both.
        /// </summary>
        private sealed class SidecarVersionProbe
        {
            [JsonProperty("schemaVersion")] public long SchemaVersion { get; set; }

            public SidecarVersionProbe()
            {
                SchemaVersion = SidecarSchemaVersion;
            }
        }

        /// <summary>Reads one JSON entry's decompressed text under the size cap.</summary>
        private static bool TryReadEntryJson(ZipArchive zip, string entryName, List<string> errors, out string json)
        {
            json = null;
            var entry = zip.GetEntry(entryName);
            try
            {
                // Cheap reject on the declared size first, but never trust it: Length is read from
                // the archive's central directory, which an attacker controls and can understate,
                // so the read below enforces the cap again against the real decompressed bytes.
                if (entry.Length > MaxJsonEntryBytes)
                {
                    errors.Add(TooLargeError(entryName));
                    return false;
                }

                string text;
                using (var entryStream = entry.Open())
                {
                    if (!TryReadBoundedText(entryStream, MaxJsonEntryBytes, out text))
                    {
                        errors.Add(TooLargeError(entryName));
                        return false;
                    }
                }

                json = text;
                return true;
            }
            catch (Exception ex)
            {
                errors.Add(entryName + ": unparseable (" + ex.Message + ")");
                return false;
            }
        }

        private static T ParseJson<T>(string json, string entryName, List<string> errors) where T : class
        {
            try
            {
                var value = CatnipJson.Deserialize<T>(json);
                if (value == null) errors.Add(entryName + ": empty");
                return value;
            }
            catch (Exception ex)
            {
                errors.Add(entryName + ": unparseable (" + ex.Message + ")");
                return null;
            }
        }

        /// <summary>Best-effort cleanup of the half-written temp archive; never masks the original failure.</summary>
        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string TooLargeError(string entryName)
        {
            return entryName + ": too large (exceeds " + MaxJsonEntryBytes + " bytes)";
        }

        /// <summary>
        /// Reads a decompressed entry into memory, aborting past <paramref name="maxBytes"/> so a
        /// zip bomb cannot exhaust memory inside Validate. Returns false if the cap is exceeded.
        /// <para>
        /// DO NOT REMOVE AS DEAD CODE. On .NET this counter never trips: ZipArchive stops the
        /// entry stream at the length declared in the central directory, and DeserializeEntry
        /// already rejects a declared length over the cap, so an understated length yields a
        /// truncated read rather than a runaway one. That truncation is a .NET implementation
        /// detail, not a zip-spec guarantee -- this assembly is netstandard2.0 and also loads
        /// into Mono/IL2CPP inside the game, where the archive implementation may hand back
        /// every decompressed byte. Unreachable on one runtime, load-bearing on another.
        /// </para>
        /// </summary>
        private static bool TryReadBoundedText(Stream stream, int maxBytes, out string text)
        {
            text = null;
            using (var buffered = new MemoryStream())
            {
                var chunk = new byte[8192];
                int read;
                while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (buffered.Length + read > maxBytes)
                        return false;
                    buffered.Write(chunk, 0, read);
                }
                buffered.Position = 0;
                // StreamReader (rather than a raw GetString) so a byte-order mark is detected and
                // stripped, as it was before the cap was introduced.
                using (var reader = new StreamReader(buffered, Encoding.UTF8, true))
                    text = reader.ReadToEnd();
                return true;
            }
        }

        private static string ComputeSha256(Stream stream)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}

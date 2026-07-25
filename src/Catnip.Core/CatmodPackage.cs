using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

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
        /// Upper bound on a JSON entry's decompressed size. Real manifests and sidecars are
        /// kilobytes; the cap stops a highly compressible entry from exhausting memory when
        /// Validate is pointed at an untrusted download.
        /// </summary>
        public const int MaxJsonEntryBytes = 1024 * 1024;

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

        private static CatmodPackage ReadInternal(string filePath, List<string> errors)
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
                        }

                        foreach (var required in RequiredEntries)
                            if (zip.GetEntry(required) == null)
                                errors.Add("missing required entry: " + required);
                        if (errors.Count > 0)
                            return null;

                        manifest = DeserializeEntry<CatmodManifest>(zip, EntryManifest, errors);
                        sidecar = DeserializeEntry<SidecarManifest>(zip, EntrySidecar, errors);
                        if (manifest != null)
                            errors.AddRange(ManifestValidator.Validate(manifest));
                        if (errors.Count > 0)
                            return null;

                        hasCover = zip.GetEntry(EntryCover) != null;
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

        private static T DeserializeEntry<T>(ZipArchive zip, string entryName, List<string> errors) where T : class
        {
            var entry = zip.GetEntry(entryName);
            try
            {
                // Cheap reject on the declared size first, but never trust it: Length is read from
                // the archive's central directory, which an attacker controls and can understate,
                // so the read below enforces the cap again against the real decompressed bytes.
                if (entry.Length > MaxJsonEntryBytes)
                {
                    errors.Add(TooLargeError(entryName));
                    return null;
                }

                string json;
                using (var entryStream = entry.Open())
                {
                    if (!TryReadBoundedText(entryStream, MaxJsonEntryBytes, out json))
                    {
                        errors.Add(TooLargeError(entryName));
                        return null;
                    }
                }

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

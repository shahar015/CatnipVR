using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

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

            using (var stream = new FileStream(outputFilePath, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var entry in RequiredEntries)
                    zip.CreateEntryFromFile(Path.Combine(sourceDirectory, entry), entry);
                var coverPath = Path.Combine(sourceDirectory, EntryCover);
                if (File.Exists(coverPath))
                    zip.CreateEntryFromFile(coverPath, EntryCover);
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
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (var required in RequiredEntries)
                        if (zip.GetEntry(required) == null)
                            errors.Add("missing required entry: " + required);
                    if (errors.Count > 0)
                        return null;

                    var manifest = DeserializeEntry<CatmodManifest>(zip, EntryManifest, errors);
                    var sidecar = DeserializeEntry<SidecarManifest>(zip, EntrySidecar, errors);
                    if (manifest != null)
                        errors.AddRange(ManifestValidator.Validate(manifest));
                    if (errors.Count > 0)
                        return null;

                    return new CatmodPackage
                    {
                        Manifest = manifest,
                        Sidecar = sidecar,
                        HasCover = zip.GetEntry(EntryCover) != null,
                        FilePath = filePath,
                        FileSizeBytes = new FileInfo(filePath).Length,
                        Sha256Hex = ComputeSha256(filePath),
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
            try
            {
                using (var reader = new StreamReader(zip.GetEntry(entryName).Open()))
                {
                    var value = CatnipJson.Deserialize<T>(reader.ReadToEnd());
                    if (value == null) errors.Add(entryName + ": empty");
                    return value;
                }
            }
            catch (Exception ex)
            {
                errors.Add(entryName + ": unparseable (" + ex.Message + ")");
                return null;
            }
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                var hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}

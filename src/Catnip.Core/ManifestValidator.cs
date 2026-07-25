using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Catnip.Core
{
    public static class ManifestValidator
    {
        // Interpreted, not RegexOptions.Compiled: these run a handful of times per manifest, so
        // the JIT cost of compiling them is never repaid -- and compilation pulls in
        // Reflection.Emit, which is unavailable under IL2CPP, where this assembly is headed.
        public static readonly Regex IdRegex = new Regex("^[a-z0-9][a-z0-9-]{1,63}$");
        public static readonly Regex VersionRegex = new Regex(@"^\d+\.\d+\.\d+$");

        public static IReadOnlyList<string> Validate(CatmodManifest manifest)
        {
            var errors = new List<string>();
            if (manifest == null)
            {
                errors.Add("manifest: missing or unparseable");
                return errors;
            }

            if (manifest.SchemaVersion != 1)
                errors.Add("schemaVersion: must be 1");
            if (manifest.Id == null || !IdRegex.IsMatch(manifest.Id))
                errors.Add("id: must be 2-64 characters using lowercase letters, digits and dashes, and start with a letter or digit");
            if (string.IsNullOrWhiteSpace(manifest.Name))
                errors.Add("name: must be non-empty");
            if (manifest.Version == null || !VersionRegex.IsMatch(manifest.Version))
                errors.Add("version: must be major.minor.patch (e.g. 1.2.3)");
            if (string.IsNullOrWhiteSpace(manifest.Author))
                errors.Add("author: must be non-empty");
            if (manifest.ModuleType != "regular")
                errors.Add("moduleType: only \"regular\" is supported in v1");
            if (manifest.GameVersions == null || manifest.GameVersions.Count == 0)
                errors.Add("gameVersions: must list at least one game version");
            else
            {
                foreach (var gv in manifest.GameVersions)
                    if (string.IsNullOrWhiteSpace(gv))
                        errors.Add("gameVersions: entries must be non-empty");
            }
            if (manifest.ManualUrl != null)
            {
                Uri uri;
                var ok = Uri.TryCreate(manifest.ManualUrl, UriKind.Absolute, out uri)
                         && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
                if (!ok)
                    errors.Add("manualUrl: must be an absolute http(s) URL");
            }
            if (manifest.Dependencies != null)
            {
                foreach (var dep in manifest.Dependencies)
                {
                    if (dep == null)
                        errors.Add("dependencies: entry must not be null");
                    else if (!IdRegex.IsMatch(dep))
                        errors.Add("dependencies: \"" + dep + "\" is not a valid mod id");
                }
            }
            return errors;
        }
    }
}

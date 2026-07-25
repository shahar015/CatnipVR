using System;

namespace Catnip.Core
{
    public sealed class RepoToolArgs
    {
        public string ModsDirectory { get; private set; }
        public string BaseUrl { get; private set; }
        public string OutputPath { get; private set; }
        public string Error { get; private set; }

        public const string Usage =
            "usage: catnip-repo --mods <directory of .catmod files> --base-url <download base url> --out <index.json path>";

        public static RepoToolArgs Parse(string[] args)
        {
            var result = new RepoToolArgs();
            // Parse is public Core API, not only the CLI's entry point: a null argv has to come
            // back as an ordinary Error like every other bad input, rather than as a
            // NullReferenceException from the loop's length check.
            if (args == null)
            {
                result.Error = "no arguments";
                return result;
            }
            for (var i = 0; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length)
                {
                    result.Error = "missing value for " + args[i];
                    return result;
                }
                // The stride below always treats the next token as this flag's value, so a value
                // that was mistyped or left out lets the FOLLOWING flag be swallowed as data:
                // "--base-url --verbose --out o" would set BaseUrl to "--verbose", satisfy every
                // later check, and publish an index whose every downloadUrl began "--verbose/"
                // while exiting 0. A wrong index reported as success is the worst failure this
                // tool has, so a flag-shaped token in value position is treated as the value being
                // absent -- which is what it is. Only a LEADING "--" marks a token as a flag;
                // dashes elsewhere are ordinary characters in urls and directory names.
                var value = args[i + 1];
                if (value != null && value.StartsWith("--", StringComparison.Ordinal))
                {
                    result.Error = "missing value for " + args[i];
                    return result;
                }
                switch (args[i])
                {
                    case "--mods": result.ModsDirectory = value; break;
                    case "--base-url": result.BaseUrl = value; break;
                    case "--out": result.OutputPath = value; break;
                    default:
                        result.Error = "unknown argument: " + args[i];
                        return result;
                }
            }
            if (result.ModsDirectory == null || result.BaseUrl == null || result.OutputPath == null)
            {
                result.Error = "missing required arguments";
                return result;
            }
            if (IsBlankBaseUrl(result.BaseUrl))
            {
                result.Error = "--base-url must not be blank: \"" + result.BaseUrl + "\"";
                return result;
            }
            return result;
        }

        /// <summary>
        /// True when a base url is nothing but whitespace and slashes ("", "   ", "/", "///").
        /// <para>
        /// This is the one value that passes the null check above and still fails inside
        /// <c>RepoIndexBuilder.Build</c>, which throws <see cref="System.ArgumentException"/> for
        /// it -- a blank base would otherwise publish root-relative download urls that resolve
        /// against whatever origin serves the index. Rejecting it here reports it the way every
        /// other bad argument is reported, with the usage line, instead of as an exception from a
        /// layer down.
        /// </para>
        /// Trimming both ends of slashes as well as whitespace, so a relative base like "/repo"
        /// -- which Build accepts and which is a legitimate way to publish -- still survives:
        /// "repo" is left over, and only a value with nothing but separators in it comes back
        /// empty.
        /// </summary>
        private static bool IsBlankBaseUrl(string value)
        {
            return value.Trim().Trim('/').Trim().Length == 0;
        }
    }
}

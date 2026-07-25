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
            for (var i = 0; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length)
                {
                    result.Error = "missing value for " + args[i];
                    return result;
                }
                switch (args[i])
                {
                    case "--mods": result.ModsDirectory = args[i + 1]; break;
                    case "--base-url": result.BaseUrl = args[i + 1]; break;
                    case "--out": result.OutputPath = args[i + 1]; break;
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

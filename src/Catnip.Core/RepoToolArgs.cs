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
                result.Error = "missing required arguments";
            return result;
        }
    }
}

using Catnip.Core;

var parsed = RepoToolArgs.Parse(args);
if (parsed.Error != null)
{
    Console.Error.WriteLine("error: " + parsed.Error);
    Console.Error.WriteLine(RepoToolArgs.Usage);
    return 1;
}

if (!Directory.Exists(parsed.ModsDirectory))
{
    Console.Error.WriteLine("error: mods directory not found: " + parsed.ModsDirectory);
    return 1;
}

var catmods = Directory.GetFiles(parsed.ModsDirectory, "*.catmod").OrderBy(p => p, StringComparer.Ordinal).ToList();
if (catmods.Count == 0)
{
    Console.Error.WriteLine("error: no .catmod files in " + parsed.ModsDirectory);
    return 1;
}

try
{
    var index = RepoIndexBuilder.Build(catmods, parsed.BaseUrl, DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
    File.WriteAllText(parsed.OutputPath, CatnipJson.Serialize(index));
    Console.WriteLine("wrote " + parsed.OutputPath + " with " + index.Mods.Count + " mod(s)");
    return 0;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}

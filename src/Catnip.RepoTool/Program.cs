using System.Globalization;
using Catnip.Core;

var parsed = RepoToolArgs.Parse(args);
if (parsed.Error != null)
{
    Console.Error.WriteLine("error: " + parsed.Error);
    Console.Error.WriteLine(RepoToolArgs.Usage);
    return 1;
}

// Everything below runs inside one guarded block. A mod author publishing a repo should never see
// a .NET stack trace and a 0xE0434352 exit code: every failure a plausible command line can reach
// -- an invalid package, an unwritable --out, a mods directory that turns unreadable between the
// Exists check and the read -- has to come back as "error: <message>" and exit 1. The catches are
// listed by the specific type that throws them rather than collapsed into catch (Exception), so an
// unexpected failure is still visibly unexpected; the backstop at the end exists only so that
// "visibly unexpected" is a clean line of output rather than a crash dump.
try
{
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

    // InvariantCulture is not optional here. Without an IFormatProvider this formats under the
    // maintainer's CurrentCulture, where ":" is the time-SEPARATOR placeholder rather than a colon
    // and "yyyy" renders in the culture's own calendar: fi-FI yields "20.41.42" (not ISO-8601, and
    // strict parsers reject it), th-TH yields Buddhist year 2569, ar-SA an UmAlQura date entirely.
    // This value is stamped into an index every consumer reads, on whatever workstation happened
    // to publish it, so the timestamp must not depend on that workstation's regional settings.
    var generatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    var index = RepoIndexBuilder.Build(catmods, parsed.BaseUrl, generatedAtUtc);
    File.WriteAllText(parsed.OutputPath, CatnipJson.Serialize(index));
    Console.WriteLine("wrote " + parsed.OutputPath + " with " + index.Mods.Count + " mod(s)");
    return 0;
}
catch (InvalidOperationException ex)
{
    // An invalid package, a duplicate mod id, or a download-file-name collision. The message is
    // already written for a human by RepoIndexBuilder and names the offending file.
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}
catch (ArgumentException ex)
{
    // Covers ArgumentNullException. Build validates its own arguments, and RepoToolArgs.Parse now
    // rejects a blank base url before it can get here, so this should be unreachable from the CLI
    // -- but Build is public and may grow new argument rules, and crash-safety at the edge must
    // not depend on the edge's own pre-validation staying in sync with it.
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}
catch (IOException ex)
{
    // Writing the index: a missing output directory (DirectoryNotFoundException), a path too long,
    // a file locked by another process, a full disk. Also covers a mods directory that becomes
    // unreadable after the Exists check above.
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}
catch (UnauthorizedAccessException ex)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}
catch (NotSupportedException ex)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}
catch (Exception ex)
{
    // Backstop. Reaching this is a bug rather than user error, so the type name is printed to make
    // the report actionable -- but it still exits 1 like every other failure, never a crash code.
    Console.Error.WriteLine("error: unexpected " + ex.GetType().Name + ": " + ex.Message);
    return 1;
}

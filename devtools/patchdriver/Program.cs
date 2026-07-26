// Headless driver for LemonLoader's MelonLoader.Installer.Core (the shipped installer is
// a MAUI GUI). Written against the SHIPPED 0.6.5.1 binary, whose PatchArguments has a
// parameterless ctor and 10 public FIELDS. Current GitHub master instead models it as
// properties with a 10-arg ctor -- source-derived code will not compile here.
//
// Usage: patchdriver <clean-base.apk> <work-dir> <melon_data.zip> <unity-deps.zip>

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

using MelonLoader.Installer.Core;

internal static class Program
{
    // The installer's own dependencies (AssetsTools.NET, BouncyCastle, AssetRipper.Primitives,
    // ...) live next to the Core dll and are not copied into our output.
    // Default resolves <repo>/tools/lemoninstaller from devtools/patchdriver/bin/<cfg>/<tfm>/.
    // tools/ is git-ignored -- run devtools/bootstrap.sh to populate it on a fresh machine.
    private static readonly string LemonDir =
        Environment.GetEnvironmentVariable("CATNIP_LEMON_DIR")
        ?? Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tools", "lemoninstaller"));

    private static int Main(string[] argv)
    {
        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            string candidate = Path.Combine(LemonDir, name.Name + ".dll");
            return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
        };

        return Run(argv);
    }

    // Kept separate so the resolver above is installed before any installer type is touched.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string[] argv)
    {
        if (argv.Length < 4)
        {
            Console.Error.WriteLine("usage: patchdriver <base.apk> <work-dir> <melon_data.zip> <unity-deps.zip>");
            return 2;
        }

        string apk = Path.GetFullPath(argv[0]);
        string work = Path.GetFullPath(argv[1]);
        string melonData = Path.GetFullPath(argv[2]);
        string unityDeps = Path.GetFullPath(argv[3]);

        foreach (var (label, p) in new[] { ("apk", apk), ("melon_data", melonData), ("unity-deps", unityDeps) })
        {
            if (!File.Exists(p))
            {
                Console.Error.WriteLine($"FATAL: {label} not found: {p}");
                return 2;
            }
        }

        string outDir = Path.Combine(work, "out");
        string tmpDir = Path.Combine(work, "tmp");
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(tmpDir);

        Console.WriteLine($"lemonDir   : {LemonDir}");
        Console.WriteLine($"apk        : {apk}");
        Console.WriteLine($"outputDir  : {outDir}");
        Console.WriteLine($"tempDir    : {tmpDir}");
        Console.WriteLine($"melonData  : {melonData}");
        Console.WriteLine($"unityDeps  : {unityDeps}  (present => download step is skipped)");
        Console.WriteLine();

        // Parameterless ctor + public fields: this is the 0.6.5.1 shape.
        var args = new PatchArguments();
        Set(args, "TargetApkPath", apk);
        Set(args, "LibraryApkPath", string.Empty);
        Set(args, "ExtraSplitApkPaths", Array.Empty<string>());
        Set(args, "OutputApkDirectory", outDir);
        Set(args, "TempDirectory", tmpDir);
        Set(args, "MelonDataPath", melonData);
        Set(args, "UnityDependenciesPath", unityDeps);
        Set(args, "PackageName", "com.steelcrategames.keeptalkingandnobodyexplodes");
        Set(args, "IsSplit", false);

        // MUST be set explicitly. DetectUnityVersion's primary path reads
        // assets/bin/Data/globalgamemanagers, which this APK does not contain, so it falls
        // back to loading data.unity3d -- and that throws NotSupportedException, because
        // AssetsTools' AssetBundleFile.Read seeks but ZipArchiveEntry.Open() on a compressed
        // entry is non-seekable. Supplying the version makes the step return early, which is
        // what the field is for. Verified 2022.3.62f3 from libunity.so and data.unity3d.
        string versionText = argv.Length > 4 ? argv[4] : "2022.3.62f3";
        var unityVersion = AssetRipper.Primitives.UnityVersion.Parse(versionText);
        Console.WriteLine($"unityVer   : {unityVersion} (supplied; auto-detect is broken for this APK)");
        Set(args, "UnityVersion", unityVersion);

        var patcher = new Patcher(args, new ConsoleLogger());

        bool ok;
        try
        {
            ok = patcher.Run();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("EXCEPTION from Patcher.Run():");
            Console.Error.WriteLine(ex);
            return 1;
        }

        Console.WriteLine();
        Console.WriteLine(ok ? "RESULT: Patcher.Run() returned TRUE" : "RESULT: Patcher.Run() returned FALSE");

        Console.WriteLine("--- output dir ---");
        if (Directory.Exists(outDir))
        {
            foreach (string f in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories))
                Console.WriteLine($"  {Path.GetRelativePath(outDir, f)}  {new FileInfo(f).Length} bytes");
        }

        // Proof the unity deps landed where RepackAPK reads them from.
        string unityNative = Path.Combine(tmpDir, "unity", "arm64-v8a");
        Console.WriteLine($"--- {unityNative} ---");
        Console.WriteLine(Directory.Exists(unityNative)
            ? string.Join("\n", Directory.GetFiles(unityNative).Select(f => "  " + Path.GetFileName(f)))
            : "  MISSING (RepackAPK would have thrown)");

        return ok ? 0 : 1;
    }

    private static void Set(object target, string field, object value)
    {
        FieldInfo fi = target.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingFieldException(target.GetType().FullName, field);
        fi.SetValue(target, value);
    }

    private sealed class ConsoleLogger : IPatchLogger
    {
        public void Log(string message) => Console.WriteLine("[patch] " + message);
    }
}

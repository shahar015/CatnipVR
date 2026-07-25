using Catnip.Core;
using Xunit;

namespace Catnip.Core.Tests;

public class RepoToolArgsTests
{
    [Fact]
    public void ParsesAllArguments()
    {
        var args = RepoToolArgs.Parse(new[]
            { "--mods", "mods-dir", "--base-url", "https://x.example/repo", "--out", "index.json" });
        Assert.Null(args.Error);
        Assert.Equal("mods-dir", args.ModsDirectory);
        Assert.Equal("https://x.example/repo", args.BaseUrl);
        Assert.Equal("index.json", args.OutputPath);
    }

    // Each argv is cast to object so xUnit's `params object[] data` receives ONE argument (the
    // string[]) instead of trying to spread it. Without the cast the compiler cannot encode a
    // string[] as the object[] params array in attribute metadata and the file does not compile
    // (CS0182) -- see the task report for the brief's original, uncastable form.
    [Theory]
    [InlineData((object)new string[0])]
    [InlineData((object)new[] { "--mods", "dir" })]
    [InlineData((object)new[] { "--mods", "dir", "--base-url", "https://x.example" })]
    [InlineData((object)new[] { "--mods", "dir", "--base-url", "https://x.example", "--out" })]
    [InlineData((object)new[] { "--unknown", "x", "--mods", "d", "--base-url", "u", "--out", "o" })]
    public void ReportsErrorForBadArguments(string[] argv)
    {
        Assert.NotNull(RepoToolArgs.Parse(argv).Error);
    }

    // A base url that is nothing but whitespace and slashes is the one bad value that survives the
    // "is it null" check and reaches RepoIndexBuilder.Build, where it throws ArgumentException.
    // Catching it here turns a crash into an ordinary usage error, and does so where it is
    // unit-testable rather than only at the CLI edge.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData("///")]
    public void ReportsErrorForBlankBaseUrl(string baseUrl)
    {
        var parsed = RepoToolArgs.Parse(new[] { "--mods", "d", "--base-url", baseUrl, "--out", "o" });
        // Not merely non-null: "missing required arguments" would also be non-null, and would mean
        // the guard never ran and the value was rejected for the wrong reason.
        Assert.NotNull(parsed.Error);
        Assert.Contains("--base-url", parsed.Error);
    }

    // "/repo" is a root-relative base that Task 5's Build deliberately accepts, so the guard must
    // not be so eager that it takes this with it.
    [Theory]
    [InlineData("/repo")]
    [InlineData("https://x.example")]
    [InlineData("https://x.example/repo/")]
    public void AcceptsNonBlankBaseUrls(string baseUrl)
    {
        var parsed = RepoToolArgs.Parse(new[] { "--mods", "d", "--base-url", baseUrl, "--out", "o" });
        Assert.Null(parsed.Error);
        // Stored verbatim: trimming is Build's job, and the value it receives must be the one typed.
        Assert.Equal(baseUrl, parsed.BaseUrl);
    }

    // The fixed two-token stride takes whatever follows a flag as that flag's value, so a dropped
    // or mistyped value lets the NEXT flag be swallowed as data. The first case below is the one
    // that matters: it used to parse cleanly, publish an index whose every downloadUrl began
    // "--verbose/", and exit 0. A wrong index that reports success is worse than any crash.
    [Theory]
    [InlineData((object)new[] { "--mods", "d", "--base-url", "--verbose", "--out", "o" })]
    [InlineData((object)new[] { "--mods", "--base-url", "u", "--out", "o" })]
    [InlineData((object)new[] { "--mods", "d", "--base-url", "u", "--out", "--force" })]
    public void ReportsErrorForFlagShapedValue(string[] argv)
    {
        var parsed = RepoToolArgs.Parse(argv);
        Assert.NotNull(parsed.Error);
        Assert.Contains("missing value for", parsed.Error);
    }

    // The counterweight to the check above: dashes are ordinary characters in urls and directory
    // names, and only a LEADING "--" marks a token as a flag.
    [Theory]
    [InlineData("my-mods-dir", "https://x.example/my-repo", "out-index.json")]
    [InlineData("mods", "/my-repo", "index.json")]
    [InlineData("-mods", "https://x.example/-repo", "-index.json")]
    public void AcceptsValuesContainingDashes(string mods, string baseUrl, string outPath)
    {
        var parsed = RepoToolArgs.Parse(new[] { "--mods", mods, "--base-url", baseUrl, "--out", outPath });
        Assert.Null(parsed.Error);
        Assert.Equal(mods, parsed.ModsDirectory);
        Assert.Equal(baseUrl, parsed.BaseUrl);
        Assert.Equal(outPath, parsed.OutputPath);
    }

    // Parse is public Core API, so a null argv has to come back as an ordinary Error like every
    // other bad input rather than as a NullReferenceException from a property access.
    [Fact]
    public void ReportsErrorForNullArgs()
    {
        var parsed = RepoToolArgs.Parse(null);
        Assert.NotNull(parsed.Error);
    }

    // Same reasoning one level down: a null element must not blow up the loop.
    [Fact]
    public void ReportsErrorForNullArgumentValue()
    {
        var parsed = RepoToolArgs.Parse(new[] { "--mods", null, "--base-url", "https://x.example", "--out", "o" });
        Assert.NotNull(parsed.Error);
    }
}

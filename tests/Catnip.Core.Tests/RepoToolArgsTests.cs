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
}

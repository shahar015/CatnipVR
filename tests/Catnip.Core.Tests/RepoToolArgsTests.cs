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
}

using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Rules;

public sealed class PathExpanderTests
{
    [Fact]
    public void ExpandsDefinedVariable()
    {
        var expected = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.True(PathExpander.TryExpand(@"%LOCALAPPDATA%\uv\cache", out var expanded));
        Assert.Equal(Path.Combine(expected, "uv", "cache"), expanded);
    }

    [Fact]
    public void RejectsUndefinedVariable()
    {
        // ExpandEnvironmentVariables tanımsız değişkeni olduğu gibi bırakır; sonuç
        // göreli bir yol olur ve çalışma dizinine göre çözülür — kabul edilemez.
        Assert.False(PathExpander.TryExpand(@"%DDC_TEST_NO_SUCH_VAR%\cache", out var expanded));
        Assert.Null(expanded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"relative\path")]
    [InlineData(@"..\..\cache")]
    public void RejectsEmptyOrRelativePaths(string? raw)
    {
        Assert.False(PathExpander.TryExpand(raw, out var expanded));
        Assert.Null(expanded);
    }

    [Fact]
    public void TrimsTrailingSeparator()
    {
        Assert.True(PathExpander.TryExpand(@"C:\ddc-test\cache\", out var expanded));
        Assert.Equal(@"C:\ddc-test\cache", expanded);
    }

    [Fact]
    public void KeepsDriveRootSeparator()
    {
        Assert.True(PathExpander.TryExpand(@"C:\", out var expanded));
        Assert.Equal(@"C:\", expanded);
    }
}

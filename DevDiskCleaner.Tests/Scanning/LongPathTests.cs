using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Tests.Scanning;

public sealed class LongPathTests
{
    [Fact]
    public void PrefixesFullyQualifiedPath()
    {
        Assert.Equal(@"\\?\C:\temp\x", LongPath.Prefix(@"C:\temp\x"));
    }

    [Fact]
    public void DoesNotPrefixTwice()
    {
        Assert.Equal(@"\\?\C:\temp\x", LongPath.Prefix(@"\\?\C:\temp\x"));
    }

    [Fact]
    public void UsesUncDevicePrefixForUncPath()
    {
        Assert.Equal(@"\\?\UNC\server\share", LongPath.Prefix(@"\\server\share"));
    }

    [Fact]
    public void LeavesRelativePathUnchanged()
    {
        Assert.Equal(@"temp\x", LongPath.Prefix(@"temp\x"));
    }

    [Fact]
    public void LeavesDevicePathUnchanged()
    {
        Assert.Equal(@"\\.\PhysicalDrive0", LongPath.Prefix(@"\\.\PhysicalDrive0"));
    }

    [Theory]
    [InlineData(@"\\?\C:\temp\x", @"C:\temp\x")]
    [InlineData(@"C:\temp\x", @"C:\temp\x")]
    [InlineData(@"\\?\UNC\server\share", @"\\server\share")]
    public void StripRemovesPrefix(string input, string expected)
    {
        Assert.Equal(expected, LongPath.Strip(input));
    }

    [Fact]
    public void RoundTripsFullyQualifiedPath()
    {
        const string path = @"C:\Users\x\AppData\Local\cache";

        Assert.Equal(path, LongPath.Strip(LongPath.Prefix(path)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RejectsBlankInput(string path)
    {
        Assert.Throws<ArgumentException>(() => LongPath.Prefix(path));
        Assert.Throws<ArgumentException>(() => LongPath.Strip(path));
    }
}

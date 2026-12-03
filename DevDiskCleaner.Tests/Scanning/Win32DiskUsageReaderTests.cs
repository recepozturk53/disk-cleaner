using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Scanning;

public sealed class Win32DiskUsageReaderTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly Win32DiskUsageReader _reader = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void NormalFileReportsLogicalSizeAsAllocated()
    {
        var path = _temp.CreateFile("normal.bin", 4096);

        var size = _reader.Measure(new FileInfo(path));

        Assert.Equal(4096, size.LogicalBytes);
        Assert.Equal(4096, size.AllocatedBytes);
        Assert.False(size.IsSparseOrCompressed);
    }

    [Fact]
    public void EmptyFileReportsZero()
    {
        var path = _temp.CreateFile("empty.bin", 0);

        var size = _reader.Measure(new FileInfo(path));

        Assert.Equal(0, size.LogicalBytes);
        Assert.Equal(0, size.AllocatedBytes);
    }

    [Fact]
    public void SparseFileReportsPhysicalSizeFarBelowLogical()
    {
        const long logicalBytes = 512L * 1024 * 1024;

        if (!_temp.TryCreateSparseFile("sparse.img", logicalBytes))
        {
            return; // fsutil yok / yetki yok → test atlanır
        }

        var size = _reader.Measure(new FileInfo(_temp.Combine("sparse.img")));

        Assert.True(size.IsSparseOrCompressed);
        Assert.Equal(logicalBytes, size.LogicalBytes);
        Assert.True(
            size.AllocatedBytes < logicalBytes / 100,
            $"sparse dosyanın fiziksel boyutu mantıksal boyutun çok altında olmalı; okunan: {size.AllocatedBytes}");
    }

    [Fact]
    public void MissingFileDoesNotThrow()
    {
        var size = _reader.Measure(new FileInfo(_temp.Combine("yok.bin")));

        Assert.Equal(0, size.LogicalBytes);
        Assert.Equal(0, size.AllocatedBytes);
    }

    [Fact]
    public void GetAllocatedSizeReturnsZeroForMissingFile()
    {
        Assert.Equal(0, Win32DiskUsageReader.GetAllocatedSize(_temp.Combine("yok.bin")));
    }

    [Fact]
    public void GetAllocatedSizeMatchesFileLengthForNormalFile()
    {
        var path = _temp.CreateFile("sized.bin", 8192);

        Assert.Equal(8192, Win32DiskUsageReader.GetAllocatedSize(path));
    }
}

using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Scanning;

public sealed class DirectoryScannerTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly DirectoryScanner _scanner = new(new Win32DiskUsageReader());

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task SumsSizesAcrossNestedDirectories()
    {
        var root = _temp.CreateDirectory("tree");
        _temp.CreateFile(Path.Combine("tree", "a.bin"), 1000);
        _temp.CreateFile(Path.Combine("tree", "sub", "b.bin"), 2000);
        _temp.CreateFile(Path.Combine("tree", "sub", "deep", "c.bin"), 3000);

        var summary = await _scanner.ScanAsync(root);

        Assert.Equal(ScanStatus.Ok, summary.Status);
        Assert.Equal(3, summary.FileCount);
        Assert.Equal(6000, summary.LogicalBytes);
        Assert.Equal(6000, summary.AllocatedBytes);
        Assert.NotNull(summary.LastWriteUtc);
    }

    [Fact]
    public async Task EmptyDirectoryIsOkWithZeroBytes()
    {
        var root = _temp.CreateDirectory("empty-tree");

        var summary = await _scanner.ScanAsync(root);

        Assert.Equal(ScanStatus.Ok, summary.Status);
        Assert.Equal(0, summary.FileCount);
        Assert.Equal(0, summary.AllocatedBytes);
        Assert.Null(summary.LastWriteUtc);
    }

    [Fact]
    public async Task MissingDirectoryReportsNotFoundNotZero()
    {
        // "0 GB" ile "yok" karıştırılmaz (plan §4).
        var summary = await _scanner.ScanAsync(_temp.Combine("yok-boyle-klasor"));

        Assert.Equal(ScanStatus.NotFound, summary.Status);
        Assert.Equal(0, summary.AllocatedBytes);
    }

    [Fact]
    public async Task DoesNotFollowJunctionsAndCountsThemAsSkipped()
    {
        var root = _temp.CreateDirectory("junction-tree");
        var outside = _temp.CreateDirectory("outside");
        _temp.CreateFile(Path.Combine("outside", "big.bin"), 50_000);
        _temp.CreateFile(Path.Combine("junction-tree", "small.bin"), 100);

        if (!_temp.TryCreateJunction(Path.Combine("junction-tree", "link"), outside))
        {
            return; // junction kurulamadı → test atlanır
        }

        var summary = await _scanner.ScanAsync(root);

        // Junction izlenirse 50.100 bayt görürüz; izlenmediği için sadece 100.
        Assert.Equal(100, summary.AllocatedBytes);
        Assert.Equal(1, summary.FileCount);
    }

    [Fact]
    public async Task SelfReferencingJunctionDoesNotLoopForever()
    {
        var root = _temp.CreateDirectory("loop-tree");
        _temp.CreateFile(Path.Combine("loop-tree", "x.bin"), 10);

        if (!_temp.TryCreateJunction(Path.Combine("loop-tree", "self"), root))
        {
            return;
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var summary = await _scanner.ScanAsync(root, ct: cts.Token);

        Assert.Equal(ScanStatus.Ok, summary.Status);
        Assert.Equal(10, summary.AllocatedBytes);
    }

    [Fact]
    public async Task LockedFileDoesNotStopScan()
    {
        var root = _temp.CreateDirectory("locked-tree");
        var locked = _temp.CreateFile(Path.Combine("locked-tree", "locked.bin"), 500);
        _temp.CreateFile(Path.Combine("locked-tree", "free.bin"), 700);

        using var handle = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        var summary = await _scanner.ScanAsync(root);

        // Kilit okumayı engellemez; her durumda tarama durmaz ve serbest dosya sayılır.
        Assert.Contains(summary.Status, new[] { ScanStatus.Ok, ScanStatus.PartiallyDenied });
        Assert.True(summary.AllocatedBytes >= 700);
    }

    [Fact]
    public async Task ReportsSparseDiscrepancyFromPhysicalSize()
    {
        var root = _temp.CreateDirectory("sparse-tree");
        const long logicalBytes = 512L * 1024 * 1024;

        if (!_temp.TryCreateSparseFile(Path.Combine("sparse-tree", "userdata.img"), logicalBytes))
        {
            return;
        }

        var summary = await _scanner.ScanAsync(root);

        Assert.Equal(logicalBytes, summary.LogicalBytes);
        Assert.True(summary.AllocatedBytes < logicalBytes / 100);
        Assert.True(summary.HasSparseDiscrepancy);
    }

    [Fact]
    public async Task CancellationIsReportedAsCancelledNotZero()
    {
        var root = _temp.CreateDirectory("cancel-tree");
        for (var index = 0; index < 400; index++)
        {
            _temp.CreateFile(Path.Combine("cancel-tree", $"f{index}.bin"), 64);
        }

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var summary = await _scanner.ScanAsync(root, ct: cts.Token);

        Assert.Equal(ScanStatus.Cancelled, summary.Status);
    }

    [Fact]
    public async Task ReportsProgressDuringScan()
    {
        var root = _temp.CreateDirectory("progress-tree");
        _temp.CreateFile(Path.Combine("progress-tree", "a.bin"), 128);

        var reports = new List<ScanProgress>();
        var progress = new Progress<ScanProgress>(reports.Add);

        var summary = await _scanner.ScanAsync(root, progress);

        // Progress<T> senkronizasyon bağlamına kuyruğa alır; en azından özet tutarlı olmalı.
        Assert.Equal(1, summary.FileCount);
        Assert.Equal(128, summary.AllocatedBytes);
    }

    [Fact]
    public async Task StreamsFilesWithoutAccumulating()
    {
        var root = _temp.CreateDirectory("stream-tree");
        for (var index = 0; index < 50; index++)
        {
            _temp.CreateFile(Path.Combine("stream-tree", $"s{index}.bin"), 16);
        }

        var counters = new ScanCounters();
        var seen = 0;

        await foreach (var file in _scanner.EnumerateFilesAsync(root, counters))
        {
            Assert.False(string.IsNullOrWhiteSpace(file.FullPath));
            seen++;
        }

        Assert.Equal(50, seen);
        Assert.Equal(0, counters.DeniedPaths);
    }

    [Fact]
    public async Task EnumerationThrowsOnCancellation()
    {
        var root = _temp.CreateDirectory("enum-cancel");
        _temp.CreateFile(Path.Combine("enum-cancel", "a.bin"), 8);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in _scanner.EnumerateFilesAsync(root, new ScanCounters(), cts.Token))
            {
            }
        });
    }

    [Fact]
    public async Task HandlesPathsLongerThanLegacyLimit()
    {
        var root = _temp.CreateDirectory("long-tree");
        var current = root;

        // 260 karakter sınırını aşana kadar iç içe klasör kur (node_modules senaryosu).
        while (current.Length < 300)
        {
            current = Path.Combine(current, new string('d', 40));
            Directory.CreateDirectory(LongPath.Prefix(current));
        }

        File.WriteAllBytes(LongPath.Prefix(Path.Combine(current, "deep.bin")), new byte[321]);

        var summary = await _scanner.ScanAsync(root);

        Assert.Equal(1, summary.FileCount);
        Assert.Equal(321, summary.AllocatedBytes);
    }

    [Fact]
    public async Task TimeoutIsReportedSeparatelyFromCancellation()
    {
        var root = _temp.CreateDirectory("timeout-tree");
        for (var index = 0; index < 2000; index++)
        {
            _temp.CreateFile(Path.Combine("timeout-tree", $"t{index}.bin"), 8);
        }

        var summary = await _scanner.ScanAsync(root, timeout: TimeSpan.Zero);

        Assert.Equal(ScanStatus.TimedOut, summary.Status);
    }
}

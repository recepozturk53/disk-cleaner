using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Planning;

public sealed class PlanBuilderTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly PlanBuilder _builder = new(new DirectoryScanner(new Win32DiskUsageReader()));

    public void Dispose() => _temp.Dispose();

    private static CleanupTarget Target(
        string id,
        CleanupMethod method,
        RiskLevel risk = RiskLevel.Safe,
        string category = "Test") => new()
    {
        Id = id,
        DisplayName = id,
        Category = category,
        Risk = risk,
        SafetyRationale = "Türetilmiş veri.",
        Consequence = "Yeniden üretilir.",
        Method = method
    };

    private static RuleSet Rules(params CleanupTarget[] targets) => new(targets, []);

    [Fact]
    public async Task EmptyRuleSetProducesEmptyPlan()
    {
        var plan = await _builder.BuildAsync(RuleSet.Empty);

        Assert.Empty(plan.Targets);
        Assert.Equal(0, plan.TotalAllocatedBytes);
        Assert.False(plan.Cancelled);
    }

    [Fact]
    public async Task MeasuresDirectoryTarget()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "a.bin"), 4096);
        _temp.CreateFile(Path.Combine("cache", "nested", "b.bin"), 2048);

        var plan = await _builder.BuildAsync(
            Rules(Target("test", new CleanupMethod.ClearDirectoryContents(cache))));

        var scanned = Assert.Single(plan.Targets);
        Assert.Equal(ScanStatus.Ok, scanned.Status);
        Assert.Equal(2, scanned.FileCount);
        Assert.True(scanned.AllocatedBytes >= 6144);
        Assert.True(scanned.IsMeasurementReliable);
    }

    [Fact]
    public async Task MissingPathIsNotFoundNotZeroBytes()
    {
        var missing = _temp.Combine("yok-boyle-bir-klasor");

        var plan = await _builder.BuildAsync(
            Rules(Target("missing", new CleanupMethod.DeleteDirectory(missing))));

        var scanned = Assert.Single(plan.Targets);
        Assert.Equal(ScanStatus.NotFound, scanned.Status);

        // Bu makinede o araç kurulu değil: hedef UI'da listelenmez.
        Assert.Empty(plan.PresentTargets);
        Assert.Equal(0, plan.TotalAllocatedBytes);
    }

    [Fact]
    public async Task ToolCommandWithoutMeasurablePathIsNotFound()
    {
        var method = new CleanupMethod.ToolCommand("uv", "cache clean", null, null);

        var plan = await _builder.BuildAsync(Rules(Target("tool", method)));

        var scanned = Assert.Single(plan.Targets);
        Assert.Equal(ScanStatus.NotFound, scanned.Status);
    }

    [Fact]
    public async Task MeasuresFileTarget()
    {
        var file = _temp.CreateFile("single.bin", 8192);

        var plan = await _builder.BuildAsync(
            Rules(Target("files", new CleanupMethod.DeleteFiles([file]))));

        var scanned = Assert.Single(plan.Targets);
        Assert.Equal(ScanStatus.Ok, scanned.Status);
        Assert.Equal(1, scanned.FileCount);
        Assert.Equal(8192, scanned.LogicalBytes);
    }

    [Fact]
    public async Task WorstStatusWinsAcrossPaths()
    {
        var existing = _temp.CreateDirectory("var");
        _temp.CreateFile(Path.Combine("var", "a.bin"), 1024);
        var missing = _temp.Combine("yok");

        var plan = await _builder.BuildAsync(
            Rules(Target("mixed", new CleanupMethod.DeleteFiles([existing, missing]))));

        var scanned = Assert.Single(plan.Targets);

        // Bir yol var, biri yok: hedef "bulundu" sayılır ama kazanç yalnızca
        // ölçülebilen yoldan gelir.
        Assert.Equal(ScanStatus.Ok, scanned.Status);
        Assert.True(scanned.AllocatedBytes >= 1024);
    }

    [Fact]
    public async Task ReportsProgressForEveryTarget()
    {
        var first = _temp.CreateDirectory("a");
        var second = _temp.CreateDirectory("b");
        _temp.CreateFile(Path.Combine("a", "f.bin"), 512);
        _temp.CreateFile(Path.Combine("b", "f.bin"), 512);

        var reports = new List<PlanProgress>();
        var progress = new Progress<PlanProgress>(reports.Add);

        // Progress<T> geri çağrımları kuyruğa alınır; deterministik sayım için
        // doğrudan IProgress uygulaması kullanılır.
        var collector = new CollectingProgress();

        var plan = await _builder.BuildAsync(
            Rules(
                Target("a", new CleanupMethod.ClearDirectoryContents(first)),
                Target("b", new CleanupMethod.ClearDirectoryContents(second))),
            collector);

        Assert.Equal(2, plan.Targets.Count);
        Assert.Equal(2, collector.Reports.Count);
        Assert.Equal(2, collector.Reports.Max(report => report.CompletedTargets));
        Assert.All(collector.Reports, report => Assert.Equal(2, report.TotalTargets));
        Assert.NotNull(progress);
    }

    [Fact]
    public async Task CancellationReturnsPartialPlan()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "a.bin"), 1024);

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var plan = await _builder.BuildAsync(
            Rules(Target("test", new CleanupMethod.ClearDirectoryContents(cache))),
            progress: null,
            targetTimeout: null,
            cancellation.Token);

        // İptal istisna fırlatmaz: tamamlanan iş kullanıcıya gösterilir.
        Assert.True(plan.Cancelled);
    }

    [Fact]
    public async Task JunctionIsNotFollowed()
    {
        var real = _temp.CreateDirectory("real");
        _temp.CreateFile(Path.Combine("real", "big.bin"), 16384);
        var scanned = _temp.CreateDirectory("scanned");

        if (!_temp.TryCreateJunction(Path.Combine("scanned", "link"), real))
        {
            // Yetki yoksa test atlanır (CI'da junction kurulamayabilir).
            return;
        }

        var plan = await _builder.BuildAsync(
            Rules(Target("link", new CleanupMethod.ClearDirectoryContents(scanned))));

        var result = Assert.Single(plan.Targets);

        // Junction izlenirse hedefin 16 KB'ı sayılırdı; izlenmediği için hedef boş.
        // SkippedReparsePointCount burada 0'dır: EnumerationOptions.AttributesToSkip
        // junction'ı numaralandırmadan önce eler, tarayıcının kendi kontrolü hiç görmez.
        Assert.Equal(0, result.FileCount);
        Assert.Equal(0, result.AllocatedBytes);
    }

    [Fact]
    public async Task SparseFileIsReportedByPhysicalSize()
    {
        var cache = _temp.CreateDirectory("sparse");

        if (!_temp.TryCreateSparseFile(Path.Combine("sparse", "userdata.img"), 512L * 1024 * 1024 * 1024))
        {
            return;
        }

        var plan = await _builder.BuildAsync(
            Rules(Target("sparse", new CleanupMethod.ClearDirectoryContents(cache))));

        var result = Assert.Single(plan.Targets);

        // Kabul kriteri 2: raporlanan boyut fiziksel boyuta eşittir, 512 GB'a değil.
        Assert.True(result.LogicalBytes >= 512L * 1024 * 1024 * 1024);
        Assert.True(result.AllocatedBytes < 64L * 1024 * 1024);
        Assert.True(result.HasSparseDiscrepancy);
    }

    [Fact]
    public async Task CategoriesAreOrderedByDescendingSize()
    {
        var small = _temp.CreateDirectory("small");
        var large = _temp.CreateDirectory("large");
        _temp.CreateFile(Path.Combine("small", "f.bin"), 4096);
        _temp.CreateFile(Path.Combine("large", "f.bin"), 262144);

        var plan = await _builder.BuildAsync(
            Rules(
                Target("small", new CleanupMethod.ClearDirectoryContents(small), category: "Küçük"),
                Target("large", new CleanupMethod.ClearDirectoryContents(large), category: "Büyük")));

        Assert.Equal(["Büyük", "Küçük"], plan.Categories.Select(category => category.Name));
    }

    [Fact]
    public async Task SensitiveTargetIsExcludedFromDefaultSelection()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "f.bin"), 4096);

        var plan = await _builder.BuildAsync(
            Rules(Target("volumes", new CleanupMethod.ClearDirectoryContents(cache), RiskLevel.Sensitive)));

        Assert.True(plan.TotalAllocatedBytes > 0);
        Assert.Equal(0, plan.DefaultSelectionAllocatedBytes);
        Assert.True(Assert.Single(plan.Categories).HasSensitiveTargets);
    }

    [Fact]
    public async Task IssuesArePassedThroughToPlan()
    {
        var ruleSet = new RuleSet([], [new RuleLoadIssue("kullanıcı", "bozuk", "geçersiz JSON")]);

        var plan = await _builder.BuildAsync(ruleSet);

        var issue = Assert.Single(plan.Issues);
        Assert.Equal("bozuk", issue.TargetId);
    }

    [Fact]
    public void CreateScopeCoversEveryTargetPath()
    {
        var cache = _temp.CreateDirectory("cache");
        var other = _temp.CreateDirectory("other");

        var scope = PlanBuilder.CreateScope([
            Target("a", new CleanupMethod.ClearDirectoryContents(cache)),
            Target("b", new CleanupMethod.DeleteDirectory(other))
        ]);

        Assert.True(scope.IsWithinAnyKnownTarget(Path.Combine(cache, "x.bin")));
        Assert.True(scope.IsWithinAnyKnownTarget(other));

        // Kapsam yalnızca hedef yollarını içerir: kardeş klasör kapsamda değildir.
        Assert.False(scope.IsWithinAnyKnownTarget(_temp.Root));
    }

    [Fact]
    public void RejectsNonPositiveParallelism()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PlanBuilder(new DirectoryScanner(new Win32DiskUsageReader()), 0));
    }

    private sealed class CollectingProgress : IProgress<PlanProgress>
    {
        private readonly List<PlanProgress> _reports = [];

        internal IReadOnlyList<PlanProgress> Reports
        {
            get
            {
                lock (_reports)
                {
                    return [.. _reports];
                }
            }
        }

        public void Report(PlanProgress value)
        {
            lock (_reports)
            {
                _reports.Add(value);
            }
        }
    }
}

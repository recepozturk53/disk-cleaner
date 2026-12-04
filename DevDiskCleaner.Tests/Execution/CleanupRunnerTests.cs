using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>
/// Yürütme sırasının testleri (plan §8). ★ Kapsam her zaman geçici test ağacı:
/// hiçbir test gerçek sistem yolunu silmez.
/// </summary>
public sealed class CleanupRunnerTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    [Fact]
    public async Task Onaylanmamis_secim_yurutulmez()
    {
        var runner = CreateRunner(FakeLockDetector.None);

        var selection = new CleanupSelection(
            [CleanupSelectionTests.Scanned("sensitive", RiskLevel.Sensitive, 1024)]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.ExecuteAsync(selection));

        Assert.Contains("SİL", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bos_secim_yurutulmez()
    {
        var runner = CreateRunner(FakeLockDetector.None);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.ExecuteAsync(CleanupSelection.Empty));
    }

    [Fact]
    public async Task Onbellek_hedefinin_icerigi_silinir_klasor_kalir()
    {
        var cache = _temp.CreateDirectory("npm-cache");
        _temp.CreateFile(Path.Combine("npm-cache", "a.bin"), 2048);

        var report = await Run(Target("npm.cache", new CleanupMethod.ClearDirectoryContents(cache)));

        var result = Assert.Single(report.Results);
        Assert.Equal(CleanupOutcome.Succeeded, result.Outcome);
        Assert.True(result.FreedBytes >= 2048);
        Assert.True(Directory.Exists(cache));
        Assert.Empty(Directory.GetFileSystemEntries(cache));
    }

    [Fact]
    public async Task Olmayan_hedef_NotFound_raporlanir_sifir_bayt_degil()
    {
        var missing = _temp.Combine("hic-olmayan-klasor");

        var report = await Run(Target("absent", new CleanupMethod.ClearDirectoryContents(missing)));

        var result = Assert.Single(report.Results);

        // "Yok" ile "0 bayt silindi" aynı şey değil (plan §4).
        Assert.Equal(CleanupOutcome.NotFound, result.Outcome);
        Assert.Equal(0, result.FreedBytes);
    }

    [Fact]
    public async Task Kapsam_disi_hedef_guard_tarafindan_engellenir()
    {
        // Hedefin yolu kapsamda, ama guard'ın kapsamı başka bir klasöre kurulu:
        // yürütme o hedefi silmez ve sebebini raporlar.
        var outside = _temp.CreateDirectory("outside");
        var victim = _temp.CreateFile(Path.Combine("outside", "precious.bin"), 1024);

        var runner = CreateRunner(FakeLockDetector.None, scopeRoots: [_temp.CreateDirectory("inside")]);
        var target = Target("outside.cache", new CleanupMethod.ClearDirectoryContents(outside));

        var report = await runner.ExecuteAsync(
            new CleanupSelection([Scanned(target, 1024)]));

        var result = Assert.Single(report.Results);

        Assert.Equal(CleanupOutcome.BlockedByGuard, result.Outcome);
        Assert.Contains("hiçbir kuralın kapsamında değil", result.Detail!, StringComparison.Ordinal);
        Assert.True(File.Exists(victim));
        Assert.Single(report.BlockedByGuard);
    }

    [Fact]
    public async Task Kilitli_hedef_varsayilan_olarak_atlanir_ve_surec_bilgisi_raporlanir()
    {
        var cache = _temp.CreateDirectory("locked-cache");
        var file = _temp.CreateFile(Path.Combine("locked-cache", "a.bin"), 1024);

        var runner = CreateRunner(FakeLockDetector.Locked(file));
        var target = Target("locked.cache", new CleanupMethod.ClearDirectoryContents(cache));

        var report = await runner.ExecuteAsync(new CleanupSelection([Scanned(target, 1024)]));

        var result = Assert.Single(report.Results);

        // ★ Uygulama süreç öldürmez; kullanıcı karar verebilsin diye tam komut
        // satırını görür (plan §8).
        Assert.Equal(CleanupOutcome.Skipped, result.Outcome);
        Assert.Contains("uvx", result.Detail!, StringComparison.Ordinal);
        Assert.Contains("serena start-mcp-server", result.Detail!, StringComparison.Ordinal);
        Assert.Contains("claude", result.Detail!, StringComparison.Ordinal);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task ProceedAnyway_kilide_ragmen_siler()
    {
        var cache = _temp.CreateDirectory("locked-cache");
        var file = _temp.CreateFile(Path.Combine("locked-cache", "a.bin"), 1024);

        var runner = CreateRunner(FakeLockDetector.Locked(file));
        var target = Target("locked.cache", new CleanupMethod.ClearDirectoryContents(cache));

        var report = await runner.ExecuteAsync(new CleanupSelection(
            [Scanned(target, 1024)],
            typedConfirmation: null,
            lockPolicy: LockPolicy.ProceedAnyway));

        var result = Assert.Single(report.Results);

        // Dosya gerçekte kilitli değil (sahte tespitçi); kullanıcı "devam" dediyse
        // silinebilenler silinir.
        Assert.Equal(CleanupOutcome.Succeeded, result.Outcome);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Bir_hedef_patlarsa_digerleri_devam_eder()
    {
        var blocked = _temp.CreateDirectory("outside");
        _temp.CreateFile(Path.Combine("outside", "x.bin"), 512);

        var good = _temp.CreateDirectory("inside", "cache");
        _temp.CreateFile(Path.Combine("inside", "cache", "y.bin"), 512);

        // Kapsam yalnızca "inside"ı kapsıyor: ilk hedef guard'a takılır, ikincisi
        // yine de yürütülür (plan §8 adım 3).
        var runner = CreateRunner(FakeLockDetector.None, scopeRoots: [_temp.Combine("inside")]);

        var report = await runner.ExecuteAsync(new CleanupSelection(
        [
            Scanned(Target("blocked", new CleanupMethod.ClearDirectoryContents(blocked)), 512),
            Scanned(Target("good", new CleanupMethod.ClearDirectoryContents(good)), 512)
        ]));

        Assert.Equal(2, report.Results.Count);
        Assert.Equal(CleanupOutcome.BlockedByGuard, report.Results[0].Outcome);
        Assert.Equal(CleanupOutcome.Succeeded, report.Results[1].Outcome);
        Assert.Empty(Directory.GetFileSystemEntries(good));
    }

    [Fact]
    public async Task Hedefler_risk_sirasiyla_yurutulur()
    {
        var safe = _temp.CreateDirectory("safe");
        var sensitive = _temp.CreateDirectory("sensitive");
        _temp.CreateFile(Path.Combine("safe", "a.bin"), 16);
        _temp.CreateFile(Path.Combine("sensitive", "b.bin"), 16);

        var report = await CreateRunner(FakeLockDetector.None).ExecuteAsync(new CleanupSelection(
            [
                Scanned(
                    Target("sensitive", new CleanupMethod.ClearDirectoryContents(sensitive), RiskLevel.Sensitive),
                    16),
                Scanned(Target("safe", new CleanupMethod.ClearDirectoryContents(safe)), 16)
            ],
            "SİL"));

        // Kullanıcı ortada iptal ederse en güvenli iş yapılmış olmalı.
        Assert.Equal(["safe", "sensitive"], report.Results.Select(result => result.Target.Id));
    }

    [Fact]
    public async Task Iptal_edilen_yurutmede_kalan_hedefler_iptal_raporlanir()
    {
        var first = _temp.CreateDirectory("first");
        var second = _temp.CreateDirectory("second");
        _temp.CreateFile(Path.Combine("first", "a.bin"), 16);
        _temp.CreateFile(Path.Combine("second", "b.bin"), 16);

        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner(FakeLockDetector.None);

        var progress = new Progress<ExecutionProgress>(_ => cancellation.Cancel());

        var report = await runner.ExecuteAsync(
            new CleanupSelection(
            [
                Scanned(Target("first", new CleanupMethod.ClearDirectoryContents(first)), 32),
                Scanned(Target("second", new CleanupMethod.ClearDirectoryContents(second)), 16)
            ]),
            progress,
            cancellation.Token);

        Assert.True(report.Cancelled);
        Assert.Equal(2, report.Results.Count);
        Assert.Contains(report.Results, result => result.Outcome == CleanupOutcome.Cancelled);
    }

    [Fact]
    public async Task Her_hedef_gunluge_yazilir()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "a.bin"), 1024);

        var journal = new ExecutionJournal(_temp.Combine("journal.jsonl"));
        var runner = CreateRunner(FakeLockDetector.None, journal: journal);
        var target = Target("npm.cache", new CleanupMethod.ClearDirectoryContents(cache));

        await runner.ExecuteAsync(new CleanupSelection([Scanned(target, 1024)]));

        var entry = Assert.Single(await journal.ReadAllAsync());
        Assert.Equal("npm.cache", entry.TargetId);
        Assert.Equal("Succeeded", entry.Outcome);
    }

    [Fact]
    public async Task Gercek_bos_alan_degisimi_ayri_raporlanir()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "a.bin"), 1024);

        var runner = CreateRunner(
            FakeLockDetector.None,
            freeSpace: new FakeFreeSpaceReader(1_000, 5_000));

        var target = Target("npm.cache", new CleanupMethod.ClearDirectoryContents(cache));
        var report = await runner.ExecuteAsync(new CleanupSelection([Scanned(target, 1024)]));

        // Ölçülen fark, hedeflerden toplanan kazançtan ayrı tutulur: arka plandaki
        // başka süreçler de disk kullanır.
        Assert.Equal(4_000, report.MeasuredFreeSpaceDelta);
        Assert.NotEqual(report.MeasuredFreeSpaceDelta, report.TotalFreedBytes);
    }

    [Fact]
    public async Task Bos_alan_olculemezse_null_raporlanir()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "a.bin"), 128);

        var runner = CreateRunner(FakeLockDetector.None, freeSpace: new FakeFreeSpaceReader(null, null));
        var target = Target("npm.cache", new CleanupMethod.ClearDirectoryContents(cache));

        var report = await runner.ExecuteAsync(new CleanupSelection([Scanned(target, 128)]));

        // null ile 0 karıştırılmaz: biri "ölçemedim", diğeri "hiç yer boşalmadı".
        Assert.Null(report.MeasuredFreeSpaceDelta);
    }

    [Fact]
    public async Task Arac_komutu_basarisiz_olursa_fallback_kullanilir_ve_bildirilir()
    {
        var cache = _temp.CreateDirectory("uv-cache");
        _temp.CreateFile(Path.Combine("uv-cache", "a.bin"), 1024);

        var method = new CleanupMethod.ToolCommand(
            "ddc-bu-arac-yok.exe",
            "cache clean",
            cache,
            new CleanupMethod.ClearDirectoryContents(cache));

        var report = await Run(Target("uv.cache", method));
        var result = Assert.Single(report.Results);

        // Plan §8: komut başarısız olursa klasör içeriği silinir, ama kullanıcı
        // aracın iç indeksinin güncellenmediğini bilmeli.
        Assert.True(result.UsedFallback);
        Assert.Equal(CleanupOutcome.Succeeded, result.Outcome);
        Assert.Contains("araç komutu başarısız", result.Detail!, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(cache));
    }

    [Fact]
    public async Task Arac_komutu_basarisiz_ve_fallback_yoksa_hedef_silinmez()
    {
        var cache = _temp.CreateDirectory("uv-cache");
        var file = _temp.CreateFile(Path.Combine("uv-cache", "a.bin"), 1024);

        var method = new CleanupMethod.ToolCommand("ddc-bu-arac-yok.exe", "cache clean", cache, null);

        var report = await Run(Target("uv.cache", method));
        var result = Assert.Single(report.Results);

        // Fallback yoksa elle silmek aracın durumunu bozabilir: hedef atlanır.
        Assert.Equal(CleanupOutcome.Failed, result.Outcome);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task Basarili_arac_komutu_kazanci_olcumle_raporlar()
    {
        var cache = _temp.CreateDirectory("uv-cache");
        var file = _temp.CreateFile(Path.Combine("uv-cache", "a.bin"), 4096);

        // Komut dosyayı gerçekten siliyor; kazanç komut öncesi/sonrası ölçümden gelir.
        var method = new CleanupMethod.ToolCommand(
            "cmd.exe",
            $"/c del /q \"{file}\"",
            cache,
            null);

        var report = await Run(Target("uv.cache", method));
        var result = Assert.Single(report.Results);

        Assert.Equal(CleanupOutcome.Succeeded, result.Outcome);
        Assert.True(result.FreedBytes >= 4096);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task KeepVersions_detector_olmadan_hicbir_seyi_silmez()
    {
        var root = _temp.CreateDirectory("ndk");
        _temp.CreateFile(Path.Combine("ndk", "27.1", "a.bin"), 64);

        var report = await Run(Target("android.ndk.unused", new CleanupMethod.KeepVersions(root)));
        var result = Assert.Single(report.Results);

        // Korunacak sürümü çözecek detector Faz 4'te; o olmadan silmek yanlış
        // sürümü silme riski taşır.
        Assert.Equal(CleanupOutcome.Skipped, result.Outcome);
        Assert.True(Directory.Exists(Path.Combine(root, "27.1")));
    }

    [Fact]
    public async Task Yonetici_gerektiren_hedef_yukseltilmemis_surecte_atlanir()
    {
        var cache = _temp.CreateDirectory("windows-temp");
        _temp.CreateFile(Path.Combine("windows-temp", "a.bin"), 64);

        var target = Target("windows.temp", new CleanupMethod.ClearDirectoryContents(cache)) with
        {
            RequiresElevation = true
        };

        var report = await CreateRunner(FakeLockDetector.None)
            .ExecuteAsync(new CleanupSelection([Scanned(target, 64)]));

        var result = Assert.Single(report.Results);

        // Broker verilmediğinde hedef atlanır: uygulama kendini yükseltmez (plan §9).
        Assert.Equal(CleanupOutcome.Skipped, result.Outcome);
        Assert.Single(Directory.GetFiles(cache));
    }

    [Fact]
    public async Task Yonetici_hedefi_brokera_devredilir_ve_sonucu_rapora_girer()
    {
        var cache = _temp.CreateDirectory("windows-temp");
        _temp.CreateFile(Path.Combine("windows-temp", "a.bin"), 64);

        var elevated = Target("windows.temp", new CleanupMethod.ClearDirectoryContents(cache)) with
        {
            RequiresElevation = true
        };

        var normal = Target(
            "npm.cache",
            new CleanupMethod.ClearDirectoryContents(_temp.CreateDirectory("npm")));

        var broker = FakeElevationBroker.Completing(("windows.temp", 4096));

        var report = await CreateRunner(FakeLockDetector.None, elevation: broker)
            .ExecuteAsync(new CleanupSelection([Scanned(elevated, 64), Scanned(normal, 0)]));

        // ★ Tek istek: hedef başına UAC istemi açılmaz (plan §9).
        Assert.Equal(1, broker.CallCount);
        Assert.Equal(["windows.temp"], broker.LastRequestedIds);

        // Yükseltilmiş hedef bu süreçte SİLİNMEDİ; işi yardımcı süreç yaptı.
        Assert.True(Directory.Exists(cache));
        Assert.Single(Directory.GetFiles(cache));

        var result = Assert.Single(report.Results.Where(r => r.Target.Id == "windows.temp"));

        Assert.Equal(CleanupOutcome.Succeeded, result.Outcome);
        Assert.Equal(4096, result.FreedBytes);
        Assert.Equal(4096, report.TotalFreedBytes);
    }

    [Fact]
    public async Task UAC_reddi_sifir_bayt_degil_atlandi_olarak_raporlanir()
    {
        var cache = _temp.CreateDirectory("windows-temp");
        _temp.CreateFile(Path.Combine("windows-temp", "a.bin"), 64);

        var elevated = Target("windows.temp", new CleanupMethod.ClearDirectoryContents(cache)) with
        {
            RequiresElevation = true
        };

        var broker = FakeElevationBroker.Declining();

        var report = await CreateRunner(FakeLockDetector.None, elevation: broker)
            .ExecuteAsync(new CleanupSelection([Scanned(elevated, 64)]));

        var result = Assert.Single(report.Results);

        // Kullanıcının "izin vermem" demesi bir hata değil, bir karar — ve hedef
        // kesinlikle silinmemiş olmalı.
        Assert.Equal(CleanupOutcome.Skipped, result.Outcome);
        Assert.Equal(0, result.FreedBytes);
        Assert.Contains("izni verilmedi", result.Detail ?? string.Empty, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(cache));
    }

    [Fact]
    public async Task Yukseltilmis_sonuc_ana_gunluge_de_yazilir()
    {
        var elevated = Target(
            "windows.temp",
            new CleanupMethod.ClearDirectoryContents(_temp.CreateDirectory("windows-temp"))) with
        {
            RequiresElevation = true
        };

        var journalPath = _temp.Combine("journal.jsonl");

        await CreateRunner(
                FakeLockDetector.None,
                journal: new ExecutionJournal(journalPath),
                elevation: FakeElevationBroker.Completing(("windows.temp", 2048)))
            .ExecuteAsync(new CleanupSelection([Scanned(elevated, 64)]));

        // Kabul kriteri 9: günlük silinen her hedefi içerir — yükseltilmiş tarafta
        // yapılan iş de dahil, yoksa kullanıcı tek dosyada tüm oturumu göremez.
        var lines = await File.ReadAllLinesAsync(journalPath);

        Assert.Single(lines);
        Assert.Contains("windows.temp", lines[0], StringComparison.Ordinal);
        Assert.Contains("2048", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Broker_kullanilamiyorsa_devretme_yapilmaz()
    {
        var cache = _temp.CreateDirectory("windows-temp");
        _temp.CreateFile(Path.Combine("windows-temp", "a.bin"), 64);

        var elevated = Target("windows.temp", new CleanupMethod.ClearDirectoryContents(cache)) with
        {
            RequiresElevation = true
        };

        var broker = FakeElevationBroker.Unavailable();

        var report = await CreateRunner(FakeLockDetector.None, elevation: broker)
            .ExecuteAsync(new CleanupSelection([Scanned(elevated, 64)]));

        // Yardımcı süreç yoksa istem bile açılmaz; hedef normal yoldan değerlendirilir
        // ve yükseltilmemiş süreçte atlanır.
        Assert.Equal(0, broker.CallCount);

        var result = Assert.Single(report.Results);

        Assert.Equal(CleanupOutcome.Skipped, result.Outcome);
        Assert.Single(Directory.GetFiles(cache));
    }

    [Fact]
    public async Task Kismi_basarida_sorunlar_raporda_gorunur()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "free.bin"), 512);
        var locked = _temp.CreateFile(Path.Combine("cache", "locked.bin"), 512);

        using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        var report = await Run(Target("cache", new CleanupMethod.ClearDirectoryContents(cache)));
        var result = Assert.Single(report.Results);

        Assert.Equal(CleanupOutcome.PartiallySucceeded, result.Outcome);
        Assert.Equal(1, result.DeletedFileCount);
        Assert.Equal(1, result.FailedFileCount);
        Assert.Single(report.Problems);
        Assert.Empty(report.Succeeded);
    }

    [Fact]
    public async Task Ilerleme_her_hedef_sonrasi_bildirilir()
    {
        var first = _temp.CreateDirectory("first");
        var second = _temp.CreateDirectory("second");
        _temp.CreateFile(Path.Combine("first", "a.bin"), 1024);
        _temp.CreateFile(Path.Combine("second", "b.bin"), 1024);

        var reports = new List<ExecutionProgress>();

        await CreateRunner(FakeLockDetector.None).ExecuteAsync(
            new CleanupSelection(
            [
                Scanned(Target("first", new CleanupMethod.ClearDirectoryContents(first)), 1024),
                Scanned(Target("second", new CleanupMethod.ClearDirectoryContents(second)), 1024)
            ]),
            new SynchronousProgress<ExecutionProgress>(reports.Add));

        Assert.Equal(2, reports.Count);
        Assert.Equal(2, reports[^1].CompletedTargets);
        Assert.True(reports[^1].FreedBytesSoFar >= 2048);
    }

    private Task<ExecutionReport> Run(CleanupTarget target)
        => CreateRunner(FakeLockDetector.None)
            .ExecuteAsync(new CleanupSelection([Scanned(target, 1024)]));

    private CleanupRunner CreateRunner(
        ILockDetector lockDetector,
        string[]? scopeRoots = null,
        ExecutionJournal? journal = null,
        IFreeSpaceReader? freeSpace = null,
        IElevationBroker? elevation = null)
    {
        var guard = new PathGuard(new RuleScope(scopeRoots ?? [_temp.Root]));

        return new CleanupRunner(
            new FileSystemExecutor(guard, new Win32DiskUsageReader()),
            new CommandExecutor(),
            new PreflightChecks(guard, lockDetector),
            journal ?? new ExecutionJournal(_temp.Combine("journal.jsonl")),
            freeSpace ?? new FakeFreeSpaceReader(null, null),
            elevation,
            // ★ Testler yükseltilmiş bir kabukta da aynı sonucu vermeli: süreç
            // yönetici olsaydı devretme hiç denenmez ve test makineye göre değişirdi.
            isElevated: () => false);
    }

    private static CleanupTarget Target(
        string id,
        CleanupMethod method,
        RiskLevel risk = RiskLevel.Safe)
        => CleanupSelectionTests.Target(id, risk, method);

    private static ScannedTarget Scanned(CleanupTarget target, long allocated)
        => new(target, allocated, allocated, 1, null, ScanStatus.Ok, 0, 0);

    public void Dispose() => _temp.Dispose();
}

/// <summary>
/// <see cref="IProgress{T}"/>'in senkron uygulaması. <c>Progress&lt;T&gt;</c>
/// bildirimleri kuyruğa alır; test bildirimlerin tamamını görmeli.
/// </summary>
internal sealed class SynchronousProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;

    public SynchronousProgress(Action<T> handler) => _handler = handler;

    public void Report(T value) => _handler(value);
}

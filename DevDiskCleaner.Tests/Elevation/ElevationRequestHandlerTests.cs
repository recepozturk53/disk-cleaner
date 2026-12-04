using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Execution;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Elevation;

/// <summary>
/// Yükseltilmiş süreçteki doğrulama kapılarının testleri (plan §9).
/// </summary>
/// <remarks>
/// ★ Hepsi geçici test ağacında çalışır; hiçbir test gerçek <c>C:\Windows\Temp</c>'e
/// dokunmaz ve hiçbiri gerçek bir süreci yükseltmez (plan §10).
/// </remarks>
public sealed class ElevationRequestHandlerTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    [Fact]
    public async Task Yonetici_hedefi_calistirilir_ve_sonuc_dondurulur()
    {
        var path = _temp.CreateDirectory("win-temp");
        _temp.CreateFile(Path.Combine("win-temp", "a.bin"), 2048);

        var handler = CreateHandler(ElevatedTarget("windows.temp", path));

        var response = await handler.HandleAsync(Request("windows.temp"));

        Assert.Equal(ElevationStatus.Completed, response.Status);

        var result = Assert.Single(response.Results);

        Assert.Equal("windows.temp", result.TargetId);
        Assert.Equal(CleanupOutcome.Succeeded, result.Outcome);
        Assert.True(result.FreedBytes >= 2048);

        // Plan §8: içerik silinir, klasör bırakılır.
        Assert.True(Directory.Exists(path));
        Assert.Empty(Directory.GetFileSystemEntries(path));
    }

    [Fact]
    public async Task Kural_kumesinde_olmayan_hedef_reddedilir()
    {
        var handler = CreateHandler(ElevatedTarget("windows.temp", _temp.CreateDirectory("win-temp")));

        var response = await handler.HandleAsync(Request("baska.hedef"));

        // ★ Yolu çağıran belirlemez; yükseltilmiş süreç yalnızca kendi
        // tanıdığı hedefi çalıştırır.
        Assert.Equal(ElevationStatus.Rejected, response.Status);
        Assert.Contains("baska.hedef", response.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Empty(response.Results);
    }

    [Fact]
    public async Task Yonetici_gerektirmeyen_hedef_yukseltilmis_surecte_calistirilmaz()
    {
        var path = _temp.CreateDirectory("npm");
        _temp.CreateFile(Path.Combine("npm", "a.bin"), 1024);

        // Yükseltme gerektirmeyen hedef: yönetici yetkisiyle yapılan iş en aza
        // indirilir, bu yüzden burada reddedilir.
        var normal = ElevatedTarget("npm.cache", path) with { RequiresElevation = false };

        var handler = CreateHandler(normal);

        var response = await handler.HandleAsync(Request("npm.cache"));

        Assert.Equal(ElevationStatus.Rejected, response.Status);
        Assert.Single(Directory.GetFiles(path));
    }

    [Fact]
    public async Task Bozuk_istek_reddedilir_ve_hicbir_sey_silinmez()
    {
        var path = _temp.CreateDirectory("win-temp");
        _temp.CreateFile(Path.Combine("win-temp", "a.bin"), 512);

        var handler = CreateHandler(ElevatedTarget("windows.temp", path));

        foreach (var json in new[] { null, "", "{bozuk", """{"version":42,"targetIds":["windows.temp"]}""" })
        {
            var response = await handler.HandleAsync(json);

            Assert.Equal(ElevationStatus.Rejected, response.Status);
        }

        Assert.Single(Directory.GetFiles(path));
    }

    [Fact]
    public async Task Hassas_hedefte_yazili_onay_yukseltilmis_tarafta_tekrar_dogrulanir()
    {
        var path = _temp.CreateDirectory("winsxs-benzeri");
        _temp.CreateFile(Path.Combine("winsxs-benzeri", "a.bin"), 512);

        var sensitive = ElevatedTarget("windows.reset", path) with
        {
            Risk = RiskLevel.Sensitive,
            RequiresExplicitConsent = true,
            EnabledByDefault = false
        };

        var handler = CreateHandler(sensitive);

        // ★ Çağıran onayı doğrulamış olsa bile burada tekrar sorulur: yükseltilmiş
        // süreç çağırana güvenmez.
        var withoutConfirmation = await handler.HandleAsync(Request("windows.reset"));

        Assert.Equal(ElevationStatus.Rejected, withoutConfirmation.Status);
        Assert.Single(Directory.GetFiles(path));

        var withWrongWord = await handler.HandleAsync(Request("windows.reset", "evet"));

        Assert.Equal(ElevationStatus.Rejected, withWrongWord.Status);
        Assert.Single(Directory.GetFiles(path));

        var approved = await handler.HandleAsync(
            Request("windows.reset", CleanupSelection.RequiredConfirmationWord));

        Assert.Equal(ElevationStatus.Completed, approved.Status);
        Assert.Empty(Directory.GetFiles(path));
    }

    [Fact]
    public async Task Kapsam_disi_yol_yukseltilmis_surecte_de_guarda_takilir()
    {
        var inScope = _temp.CreateDirectory("win-temp");

        // Hedefin yolu kapsamın dışında: guard'ı yükseltilmiş süreçte de geçmemeli.
        var outOfScope = ElevatedTarget("windows.temp", _temp.Combine("win-temp"));

        var handler = new ElevationRequestHandler(
            new RuleSet([outOfScope], []),
            _ =>
            {
                // Kapsam kasten BAŞKA bir klasör: guard hedefin yolunu reddetmeli.
                var guard = new PathGuard(new RuleScope([_temp.Combine("baska-kapsam")]));

                return new CleanupRunner(
                    new FileSystemExecutor(guard, new Win32DiskUsageReader()),
                    new CommandExecutor(),
                    new PreflightChecks(guard, FakeLockDetector.None),
                    new ExecutionJournal(_temp.Combine("journal.jsonl")),
                    new FakeFreeSpaceReader(null, null),
                    elevation: null,
                    isElevated: () => true);
            });

        Directory.CreateDirectory(inScope);

        var response = await handler.HandleAsync(Request("windows.temp"));

        var result = Assert.Single(response.Results);

        Assert.Equal(CleanupOutcome.BlockedByGuard, result.Outcome);
        Assert.Equal(0, result.FreedBytes);
    }

    [Fact]
    public async Task Iptal_edilen_yurutme_iptal_olarak_raporlanir()
    {
        var path = _temp.CreateDirectory("win-temp");
        _temp.CreateFile(Path.Combine("win-temp", "a.bin"), 512);

        var handler = CreateHandler(ElevatedTarget("windows.temp", path));

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var response = await handler.HandleAsync(Request("windows.temp"), cancelled.Token);

        // İptal "0 bayt kazanıldı" değil: iş yapılmadı ve öyle raporlanır.
        Assert.Equal(ElevationStatus.Cancelled, response.Status);
        Assert.Single(Directory.GetFiles(path));
    }

    private ElevationRequestHandler CreateHandler(params CleanupTarget[] targets)
        => new(
            new RuleSet(targets, []),
            resolved =>
            {
                var guard = new PathGuard(new RuleScope([_temp.Root]));

                return new CleanupRunner(
                    new FileSystemExecutor(guard, new Win32DiskUsageReader()),
                    new CommandExecutor(),
                    new PreflightChecks(guard, FakeLockDetector.None),
                    new ExecutionJournal(_temp.Combine("journal.jsonl")),
                    new FakeFreeSpaceReader(null, null),
                    elevation: null,
                    // Yükseltilmiş süreci temsil ediyoruz: hedefler burada çalışır,
                    // başka bir sürece devredilmez.
                    isElevated: () => true);
            });

    private static CleanupTarget ElevatedTarget(string id, string path) => new()
    {
        Id = id,
        DisplayName = id,
        Category = "Yönetici Hedefleri",
        Risk = RiskLevel.Safe,
        SafetyRationale = "test gerekçesi",
        Consequence = "test sonucu. Yönetici izni istenir.",
        Method = new CleanupMethod.ClearDirectoryContents(path),
        RequiresElevation = true
    };

    private static string Request(string targetId, string? confirmation = null)
        => new ElevationRequest
        {
            TargetIds = [targetId],
            TypedConfirmation = confirmation
        }.ToJson();

    public void Dispose() => _temp.Dispose();
}

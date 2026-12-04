using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>Yürütme öncesi kontrollerin testleri (plan §8 adım 1).</summary>
public sealed class PreflightChecksTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    [Fact]
    public void Var_olan_hedef_is_olarak_gorulur()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "a.bin"), 64);

        var result = Create(FakeLockDetector.None)
            .Inspect(CleanupSelectionTests.Target(
                "cache",
                RiskLevel.Safe,
                new CleanupMethod.ClearDirectoryContents(cache)));

        Assert.True(result.HasWork);
        Assert.Empty(result.GuardRejections);
        Assert.False(result.IsLocked);
    }

    [Fact]
    public void Tarama_sonrasi_silinmis_hedefte_is_kalmaz()
    {
        var missing = _temp.Combine("gone");

        var result = Create(FakeLockDetector.None)
            .Inspect(CleanupSelectionTests.Target(
                "gone",
                RiskLevel.Safe,
                new CleanupMethod.ClearDirectoryContents(missing)));

        // Tarama ile yürütme arasında dakikalar geçebilir.
        Assert.False(result.HasWork);
    }

    [Fact]
    public void Kapsam_disi_hedef_tamamen_engellenmis_sayilir()
    {
        var outside = _temp.CreateDirectory("outside");

        var preflight = new PreflightChecks(
            new PathGuard(new RuleScope([_temp.CreateDirectory("inside")])),
            FakeLockDetector.None);

        var result = preflight.Inspect(CleanupSelectionTests.Target(
            "outside",
            RiskLevel.Safe,
            new CleanupMethod.ClearDirectoryContents(outside)));

        Assert.True(result.IsFullyBlocked);
        Assert.Single(result.GuardRejections);
    }

    [Fact]
    public void Kilitli_hedefte_surec_bilgisi_doner()
    {
        var cache = _temp.CreateDirectory("cache");
        var file = _temp.CreateFile(Path.Combine("cache", "a.bin"), 64);

        var result = Create(FakeLockDetector.Locked(file))
            .Inspect(CleanupSelectionTests.Target(
                "cache",
                RiskLevel.Safe,
                new CleanupMethod.ClearDirectoryContents(cache)));

        Assert.True(result.IsLocked);

        var process = Assert.Single(result.LockingProcesses);

        // ★ Kullanıcı körlemesine öldürmesin diye tam komut satırı gösterilir.
        Assert.Equal(4242, process.ProcessId);
        Assert.Contains("start-mcp-server", process.Describe(), StringComparison.Ordinal);
        Assert.Contains("claude", process.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Arac_komutu_olculecek_yolu_olmasa_da_is_sayilir()
    {
        var result = Create(FakeLockDetector.None)
            .Inspect(CleanupSelectionTests.Target(
                "docker.builder",
                RiskLevel.Safe,
                new CleanupMethod.ToolCommand("docker", "builder prune -af", null, null)));

        // Komutun ölçülecek klasörü olmasa da çalıştırılabilir.
        Assert.True(result.HasWork);
        Assert.True(result.IsToolCommand);
    }

    [Fact]
    public void Komut_satiri_okunamayan_surec_bilinmiyor_olarak_gosterilir()
    {
        var process = new Core.Execution.LockingProcess(99, "node", null, null, null, @"C:\x\y.bin");

        // Boş bırakılıp "zararsız süreç" izlenimi verilmez.
        Assert.Contains("komut satırı okunamadı", process.Describe(), StringComparison.Ordinal);
    }

    private PreflightChecks Create(Core.Execution.ILockDetector detector)
        => new(new PathGuard(new RuleScope([_temp.Root])), detector);

    public void Dispose() => _temp.Dispose();
}

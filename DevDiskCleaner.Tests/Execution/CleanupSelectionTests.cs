using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>Onay kapısının testleri (plan §7 adım 4).</summary>
public sealed class CleanupSelectionTests
{
    [Fact]
    public void Bos_secim_onaylanmaz()
    {
        var selection = new CleanupSelection([]);

        Assert.False(selection.IsApproved);
        Assert.Equal("Seçili hedef yok.", selection.RejectionReason);
    }

    [Fact]
    public void Guvenli_hedefler_yazili_onay_istemez()
    {
        var selection = new CleanupSelection([Scanned("npm.cache", RiskLevel.Safe, 1024)]);

        Assert.False(selection.RequiresTypedConfirmation);
        Assert.True(selection.IsApproved);
        Assert.Null(selection.RejectionReason);
    }

    [Fact]
    public void Hassas_hedef_secilince_yazili_onay_zorunlu()
    {
        var selection = new CleanupSelection([Scanned("docker.volumes", RiskLevel.Sensitive, 2048)]);

        Assert.True(selection.RequiresTypedConfirmation);
        Assert.False(selection.IsApproved);
        Assert.Contains("SİL", selection.RejectionReason!, StringComparison.Ordinal);
    }

    [Fact]
    public void Yanlis_onay_kelimesi_kabul_edilmez()
    {
        var selection = new CleanupSelection(
            [Scanned("docker.volumes", RiskLevel.Sensitive, 2048)],
            "evet");

        Assert.False(selection.IsApproved);
    }

    [Fact]
    public void Dogru_onay_kelimesi_secimi_onaylar()
    {
        var selection = new CleanupSelection(
            [Scanned("docker.volumes", RiskLevel.Sensitive, 2048)],
            " sil ");

        // Baştaki/sondaki boşluk ve büyük-küçük harf kullanıcıyı cezalandırmaz.
        Assert.True(selection.IsApproved);
    }

    [Fact]
    public void RequiresExplicitConsent_isaretli_orta_riskli_hedef_de_onay_ister()
    {
        var target = Scanned("ide.workspace", RiskLevel.Moderate, 512) with
        {
            Target = Target("ide.workspace", RiskLevel.Moderate) with { RequiresExplicitConsent = true }
        };

        var selection = new CleanupSelection([target]);

        Assert.True(selection.RequiresTypedConfirmation);
        Assert.False(selection.IsApproved);
    }

    [Fact]
    public void Hedefler_risk_sirasina_gore_dizilir()
    {
        var selection = new CleanupSelection(
            [
                Scanned("sensitive", RiskLevel.Sensitive, 10_000),
                Scanned("safe-small", RiskLevel.Safe, 10),
                Scanned("moderate", RiskLevel.Moderate, 5_000),
                Scanned("safe-big", RiskLevel.Safe, 1_000)
            ],
            "SİL");

        // Plan §8 adım 2: Safe → Moderate → Sensitive; grup içinde büyük kazanç önce.
        Assert.Equal(
            ["safe-big", "safe-small", "moderate", "sensitive"],
            selection.Targets.Select(target => target.Target.Id));
    }

    [Fact]
    public void NotFound_hedefler_secime_girmez()
    {
        var present = Scanned("present", RiskLevel.Safe, 1024);
        var missing = Scanned("missing", RiskLevel.Safe, 0) with { Status = ScanStatus.NotFound };

        var selection = new CleanupSelection([present, missing]);

        Assert.Single(selection.Targets);
        Assert.Equal("present", selection.Targets[0].Target.Id);
    }

    [Fact]
    public void Tahmini_kazanc_fiziksel_boyut_toplamidir()
    {
        var selection = new CleanupSelection(
            [Scanned("a", RiskLevel.Safe, 1_000), Scanned("b", RiskLevel.Safe, 2_000)]);

        Assert.Equal(3_000, selection.EstimatedAllocatedBytes);
    }

    [Fact]
    public void Yonetici_gerektiren_hedefler_ayri_listelenir()
    {
        var elevated = Scanned("windows.temp", RiskLevel.Safe, 1024) with
        {
            Target = Target("windows.temp", RiskLevel.Safe) with { RequiresElevation = true }
        };

        var selection = new CleanupSelection([elevated, Scanned("npm", RiskLevel.Safe, 1024)]);

        Assert.Single(selection.ElevationRequired);
    }

    internal static CleanupTarget Target(string id, RiskLevel risk, CleanupMethod? method = null) => new()
    {
        Id = id,
        DisplayName = id,
        Category = "Test",
        Risk = risk,
        SafetyRationale = "test gerekçesi",
        Consequence = "test sonucu",
        Method = method ?? new CleanupMethod.ClearDirectoryContents(@"C:\test\cache\dir")
    };

    internal static ScannedTarget Scanned(
        string id,
        RiskLevel risk,
        long allocated,
        CleanupMethod? method = null)
        => new(Target(id, risk, method), allocated, allocated, 1, null, ScanStatus.Ok, 0, 0);
}

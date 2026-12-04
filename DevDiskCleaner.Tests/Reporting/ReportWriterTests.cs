using System.Text.Json;
using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Reporting;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Reporting;

/// <summary>
/// Rapor dışa aktarmanın testleri (plan §7 adım 4 ve 6, Faz 5).
/// </summary>
public sealed class ReportWriterTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    private static readonly DateTimeOffset Stamp = new(2026, 12, 4, 14, 30, 0, TimeSpan.FromHours(3));

    [Fact]
    public void Dry_run_her_hedefte_yol_boyut_risk_gerekce_ve_sonuc_yazar()
    {
        var text = ReportWriter.WriteDryRun(Selection(), ReportFormat.PlainText, Stamp);

        // Plan §7: "Her satır: yol, boyut, risk, NEDEN GÜVENLİ, SONUÇ".
        Assert.Contains(@"C:\test\cache\uv", text, StringComparison.Ordinal);
        Assert.Contains("uv paket önbelleği", text, StringComparison.Ordinal);
        Assert.Contains("Güvenli", text, StringComparison.Ordinal);
        Assert.Contains("neden güvenli: sadece indirilmiş arşivler", text, StringComparison.Ordinal);
        Assert.Contains("sonuç: yeniden indirilir", text, StringComparison.Ordinal);

        // Hiçbir şey silinmediği raporun başında yazılı olmalı.
        Assert.Contains("hiçbir şey silinmedi", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Olculemeyen_hedefte_boyut_yerine_olculemedi_yazar()
    {
        var unreliable = new ScannedTarget(
            Target("locked.cache", RiskLevel.Safe, @"C:\test\cache\locked"),
            LogicalBytes: 0,
            AllocatedBytes: 0,
            FileCount: 0,
            LastWriteUtc: null,
            Status: ScanStatus.Locked,
            DeniedPathCount: 0,
            SkippedReparsePointCount: 0);

        var text = ReportWriter.WriteDryRun(
            new CleanupSelection([unreliable]),
            ReportFormat.PlainText,
            Stamp);

        // ★ Kabul kriteri 5: "0 B" ile "ölçemedim" karıştırılmaz.
        Assert.Contains("ölçülemedi", text, StringComparison.Ordinal);
        Assert.DoesNotContain("locked.cache — 0 B", text, StringComparison.Ordinal);
        Assert.Contains("tam ölçülemedi", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Sparse_farki_raporda_aciklanir()
    {
        var sparse = new ScannedTarget(
            Target("sparse.cache", RiskLevel.Safe, @"C:\test\cache\sparse"),
            LogicalBytes: 512L * 1024 * 1024 * 1024,
            AllocatedBytes: 4096,
            FileCount: 1,
            LastWriteUtc: null,
            Status: ScanStatus.Ok,
            DeniedPathCount: 0,
            SkippedReparsePointCount: 0);

        var text = ReportWriter.WriteDryRun(
            new CleanupSelection([sparse]),
            ReportFormat.PlainText,
            Stamp);

        // Plan §2: kazanç fiziksel boyut; mantıksal boyut farkı açıklanır, kazanç
        // olarak sayılmaz.
        Assert.Contains("sparse dosya", text, StringComparison.Ordinal);
        Assert.Contains("512,0 GB", text, StringComparison.Ordinal);
        Assert.Contains("4,0 KB", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Yonetici_hedefi_raporda_isaretlenir()
    {
        var elevated = new ScannedTarget(
            Target("windows.temp", RiskLevel.Safe, @"C:\test\cache\win") with
            {
                RequiresElevation = true
            },
            1024, 1024, 1, null, ScanStatus.Ok, 0, 0);

        var text = ReportWriter.WriteDryRun(
            new CleanupSelection([elevated]),
            ReportFormat.PlainText,
            Stamp);

        Assert.Contains("yönetici yetkisi gerekir", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Json_raporu_ham_bayt_tasir()
    {
        var json = ReportWriter.WriteDryRun(Selection(), ReportFormat.Json, Stamp);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("dry-run", root.GetProperty("kind").GetString());

        var target = root.GetProperty("targets")[0];

        // ★ Makine okuyucusu yuvarlanmış metni yeniden toplayamaz: ham bayt şart.
        Assert.Equal(51_539_607_552, target.GetProperty("allocatedBytes").GetInt64());
        Assert.True(target.GetProperty("measurementReliable").GetBoolean());
        Assert.Equal("Safe", target.GetProperty("risk").GetString());
        Assert.False(string.IsNullOrWhiteSpace(target.GetProperty("safetyRationale").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(target.GetProperty("consequence").GetString()));
    }

    [Fact]
    public void Markdown_tablosu_boru_isareti_tasiyan_metinde_bozulmaz()
    {
        var tricky = new ScannedTarget(
            Target("pipe.cache", RiskLevel.Safe, @"C:\test\cache\pipe") with
            {
                Consequence = "a | b satırı\nikinci satır"
            },
            1024, 1024, 1, null, ScanStatus.Ok, 0, 0);

        var text = ReportWriter.WriteDryRun(
            new CleanupSelection([tricky]),
            ReportFormat.Markdown,
            Stamp);

        var rows = text.Split('\n').Where(line => line.StartsWith("| pipe", StringComparison.Ordinal)).ToArray();

        // Kaçırılmamış bir boru işareti veya satır sonu tabloyu ikiye bölerdi.
        Assert.Single(rows);
        Assert.Contains(@"a \| b", rows[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Sonuc_raporu_olculemeyen_disk_degisimini_sifirdan_ayirir()
    {
        var unknown = ReportWriter.WriteResult(
            new ExecutionReport([], false, null, TimeSpan.FromSeconds(3)),
            ReportFormat.PlainText,
            Stamp);

        Assert.Contains("okunamadı", unknown, StringComparison.Ordinal);
        Assert.Contains("\"0 bayt\" sonucu değildir", unknown, StringComparison.Ordinal);

        var known = ReportWriter.WriteResult(
            new ExecutionReport([], false, 2048, TimeSpan.FromSeconds(3)),
            ReportFormat.PlainText,
            Stamp);

        Assert.Contains("2,0 KB", known, StringComparison.Ordinal);
    }

    [Fact]
    public void Sonuc_raporu_atlanan_ve_reddedilen_hedefi_gosterir()
    {
        var target = Target("locked", RiskLevel.Safe, @"C:\test\cache\locked");

        var report = new ExecutionReport(
            [
                TargetExecutionResult.Skip(target, "kilitli — atlandı"),
                TargetExecutionResult.Blocked(
                    Target("blocked", RiskLevel.Safe, @"C:\test\cache\blocked"),
                    "korunan sistem klasörü")
            ],
            Cancelled: false,
            MeasuredFreeSpaceDelta: 0,
            Elapsed: TimeSpan.FromSeconds(1));

        var text = ReportWriter.WriteResult(report, ReportFormat.PlainText, Stamp);

        // Plan §4: atlanan iş de rapora girer; sessizce kaybolmaz.
        Assert.Contains("kilitli — atlandı", text, StringComparison.Ordinal);
        Assert.Contains("güvenlik kontrolü reddetti", text, StringComparison.Ordinal);
        Assert.Contains("korunan sistem klasörü", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rapor_dosyaya_yazilir_ve_klasoru_olusturulur()
    {
        var path = _temp.Combine("raporlar", "alt", ReportWriter.SuggestFileName(ReportFormat.PlainText, Stamp));

        await ReportWriter.WriteToFileAsync(path, "içerik");

        Assert.True(File.Exists(path));
        Assert.Equal("içerik", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public void Dosya_adi_zaman_damgali_ve_bicime_uygun_uzantili()
    {
        Assert.Equal(
            "devdiskcleaner-rapor-20261204-143000.txt",
            ReportWriter.SuggestFileName(ReportFormat.PlainText, Stamp));

        Assert.EndsWith(".json", ReportWriter.SuggestFileName(ReportFormat.Json, Stamp), StringComparison.Ordinal);
        Assert.EndsWith(".md", ReportWriter.SuggestFileName(ReportFormat.Markdown, Stamp), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(-5, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1,0 KB")]
    [InlineData(51_539_607_552, "48,0 GB")]
    public void Bayt_metni_turkce_bicimlenir(long bytes, string expected)
        => Assert.Equal(expected, ByteText.Format(bytes));

    private static CleanupSelection Selection()
        => new([
            new ScannedTarget(
                Target("uv.cache", RiskLevel.Safe, @"C:\test\cache\uv") with
                {
                    DisplayName = "uv paket önbelleği",
                    SafetyRationale = "sadece indirilmiş arşivler",
                    Consequence = "yeniden indirilir"
                },
                LogicalBytes: 51_539_607_552,
                AllocatedBytes: 51_539_607_552,
                FileCount: 1234,
                LastWriteUtc: null,
                Status: ScanStatus.Ok,
                DeniedPathCount: 0,
                SkippedReparsePointCount: 0,
                Detection: DetectionResult.Detected("uv 0.5 bulundu"))
        ]);

    private static CleanupTarget Target(string id, RiskLevel risk, string path) => new()
    {
        Id = id,
        DisplayName = id,
        Category = "Test",
        Risk = risk,
        SafetyRationale = "test gerekçesi",
        Consequence = "test sonucu",
        Method = new CleanupMethod.ClearDirectoryContents(path)
    };

    public void Dispose() => _temp.Dispose();
}

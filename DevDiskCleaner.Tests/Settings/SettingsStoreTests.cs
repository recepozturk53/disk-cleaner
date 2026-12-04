using DevDiskCleaner.Core.Reporting;
using DevDiskCleaner.Core.Settings;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Settings;

/// <summary>
/// Ayar deposunun testleri (plan §11, Faz 5). ★ Hepsi geçici ağaçta; gerçek
/// <c>%APPDATA%</c> dosyasına dokunulmaz.
/// </summary>
public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    [Fact]
    public async Task Dosya_yoksa_varsayilanlar_doner()
    {
        var store = new SettingsStore(_temp.Combine("yok", "settings.json"));

        var settings = await store.LoadAsync();

        Assert.Equal(AppSettings.Default, settings);
        Assert.Null(store.LastError);
    }

    [Fact]
    public async Task Kaydedilen_ayar_geri_yuklenir()
    {
        var store = new SettingsStore(_temp.Combine("cfg", "settings.json"));

        var saved = AppSettings.Default with
        {
            TargetTimeoutSeconds = 300,
            ScanParallelism = 4,
            ReportFormat = ReportFormat.Markdown,
            AutoSaveReport = true,
            ReportDirectory = _temp.Combine("raporlar")
        };

        Assert.True(await store.SaveAsync(saved));

        var loaded = await new SettingsStore(store.FilePath).LoadAsync();

        Assert.Equal(300, loaded.TargetTimeoutSeconds);
        Assert.Equal(4, loaded.ScanParallelism);
        Assert.Equal(ReportFormat.Markdown, loaded.ReportFormat);
        Assert.True(loaded.AutoSaveReport);
        Assert.Equal(saved.ReportDirectory, loaded.ReportDirectory);
    }

    [Fact]
    public async Task Bozuk_dosya_uygulamayi_durdurmaz_sebebi_bildirilir()
    {
        var path = _temp.CreateFile("settings.json", 0);
        await File.WriteAllTextAsync(path, "{ bu json degil ");

        var store = new SettingsStore(path);
        var settings = await store.LoadAsync();

        // ★ Bozuk ayar dosyası uygulamayı açılmaz hale getirmemeli.
        Assert.Equal(AppSettings.Default, settings);

        // Ama sessizce yutulmamalı: kullanıcı neden uygulanmadığını bilmeli.
        Assert.NotNull(store.LastError);
        Assert.Contains("bozuk JSON", store.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tanimayan_surum_yuklenmez()
    {
        var path = _temp.CreateFile("settings.json", 0);
        await File.WriteAllTextAsync(path, """{"version":99,"targetTimeoutSeconds":5}""");

        var store = new SettingsStore(path);
        var settings = await store.LoadAsync();

        Assert.Equal(AppSettings.Default, settings);
        Assert.Contains("tanınmıyor", store.LastError ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 120)]
    [InlineData(-1, 120)]
    [InlineData(1, AppSettings.MinimumTargetTimeoutSeconds)]
    [InlineData(999_999, AppSettings.MaximumTargetTimeoutSeconds)]
    [InlineData(300, 300)]
    public void Aralik_disi_zaman_asimi_duzeltilir(int given, int expected)
    {
        // ★ Sıfır zaman aşımı her hedefi anında "ölçülemedi" yapar; sessizce
        // kabul edilmez.
        var settings = (AppSettings.Default with { TargetTimeoutSeconds = given }).Normalized();

        Assert.Equal(expected, settings.TargetTimeoutSeconds);
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(-4, 8)]
    [InlineData(1, 1)]
    [InlineData(999, AppSettings.MaximumParallelism)]
    public void Aralik_disi_paralellik_duzeltilir(int given, int expected)
    {
        var settings = (AppSettings.Default with { ScanParallelism = given }).Normalized();

        Assert.Equal(expected, settings.ScanParallelism);
    }

    [Fact]
    public void Tanimsiz_rapor_bicimi_varsayilana_duser()
    {
        var settings = (AppSettings.Default with { ReportFormat = (ReportFormat)99 }).Normalized();

        Assert.Equal(ReportFormat.PlainText, settings.ReportFormat);
    }

    [Fact]
    public void Bos_rapor_klasoru_varsayilan_konuma_duser()
    {
        var settings = (AppSettings.Default with { ReportDirectory = "   " }).Normalized();

        Assert.Null(settings.ReportDirectory);
        Assert.Contains("DevDiskCleaner", settings.EffectiveReportDirectory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Yazilamayan_konum_istisna_firlatmaz()
    {
        // Dosya olan bir yolu klasör gibi kullanmak yazmayı başarısız kılar.
        var blocker = _temp.CreateFile("engel", 4);

        var store = new SettingsStore(Path.Combine(blocker, "settings.json"));

        Assert.False(await store.SaveAsync(AppSettings.Default));
        Assert.NotNull(store.LastError);
    }

    public void Dispose() => _temp.Dispose();
}

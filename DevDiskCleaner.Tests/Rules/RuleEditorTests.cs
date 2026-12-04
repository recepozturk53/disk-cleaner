using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Rules;

/// <summary>
/// Kural düzenleyicisinin testleri (plan §11, Faz 5).
/// </summary>
/// <remarks>
/// ★ Hepsi geçici ağaçta çalışır; gerçek <c>%APPDATA%\DevDiskCleaner\rules.json</c>
/// dosyasına dokunulmaz (plan §10).
/// </remarks>
public sealed class RuleEditorTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    [Fact]
    public async Task Dosya_yoksa_duzenlemeye_baslanacak_iskelet_doner()
    {
        var editor = new RuleEditor(_temp.Combine("rules.json"));

        var text = await editor.ReadAsync();

        Assert.Contains("schemaVersion", text, StringComparison.Ordinal);
        Assert.Contains("safetyRationale", text, StringComparison.Ordinal);

        // İskeletin kendisi de geçerli olmalı: kullanıcı onu kaydedebilmeli.
        var validation = await editor.ValidateAsync(text);

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
    }

    [Fact]
    public async Task Gecerli_kural_kaydedilir()
    {
        var editor = new RuleEditor(_temp.Combine("cfg", "rules.json"));

        var validation = await editor.SaveAsync(Rules(
            """
            {
              "id": "test.onbellek",
              "displayName": "Test önbelleği",
              "category": "Test",
              "risk": "Safe",
              "path": "%LOCALAPPDATA%\\TestArac\\cache",
              "method": { "type": "ClearDirectoryContents" },
              "safetyRationale": "yalnızca indirilmiş arşivler",
              "consequence": "yeniden indirilir"
            }
            """));

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        Assert.True(File.Exists(editor.FilePath));

        // Geçici dosya ortada bırakılmaz.
        Assert.False(File.Exists(editor.FilePath + ".tmp"));
    }

    [Fact]
    public async Task Bozuk_json_kaydedilmez_ve_mevcut_dosya_korunur()
    {
        var editor = new RuleEditor(_temp.Combine("rules.json"));

        await editor.SaveAsync(Rules(
            """
            {
              "id": "iyi.hedef",
              "displayName": "İyi hedef",
              "category": "Test",
              "risk": "Safe",
              "path": "%LOCALAPPDATA%\\Iyi\\cache",
              "method": { "type": "ClearDirectoryContents" },
              "safetyRationale": "gerekçe",
              "consequence": "sonuç"
            }
            """));

        var before = await File.ReadAllTextAsync(editor.FilePath);

        var validation = await editor.SaveAsync("{ bu json degil ");

        Assert.False(validation.IsValid);
        Assert.NotEmpty(validation.Errors);

        // ★ Geçersiz metin dosyaya dokunmaz: kullanıcı çalışan kuralını kaybetmez.
        Assert.Equal(before, await File.ReadAllTextAsync(editor.FilePath));
    }

    [Fact]
    public async Task Eksik_guvenlik_metni_hata_olarak_bildirilir()
    {
        var editor = new RuleEditor(_temp.Combine("rules.json"));

        var validation = await editor.ValidateAsync(Rules(
            """
            {
              "id": "metinsiz.hedef",
              "displayName": "Metinsiz hedef",
              "category": "Test",
              "risk": "Safe",
              "path": "%LOCALAPPDATA%\\Metinsiz\\cache",
              "method": { "type": "ClearDirectoryContents" }
            }
            """));

        // Kabul kriteri 8: her hedefin gerekçe ve sonuç metni olmalı.
        Assert.False(validation.IsValid);
        Assert.Contains(
            validation.Errors,
            error => error.Contains("metinsiz.hedef", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Risk_dusurme_denemesi_kaydetmeyi_engellemez_ama_yok_sayilir()
    {
        var editor = new RuleEditor(_temp.Combine("rules.json"));

        // Docker volume hedefi gömülü kuralda Sensitive; Safe'e çekmeye çalışıyoruz.
        var validation = await editor.ValidateAsync(Rules(
            """
            {
              "id": "docker.volumes",
              "risk": "Safe"
            }
            """));

        var ruleSet = await new RuleLoader(
            [new BuiltInRules(), new TextRuleProvider(Rules("""
            {
              "id": "docker.volumes",
              "risk": "Safe"
            }
            """))]).LoadAsync();

        var volumes = ruleSet.Targets.FirstOrDefault(target => target.Id == "docker.volumes");

        // ★ Risk düşürme engeli: metin kabul edilse de risk düşmez.
        Assert.NotNull(volumes);
        Assert.Equal(RiskLevel.Sensitive, volumes.Risk);

        // Kullanıcı denemesinin yok sayıldığını görmeli.
        Assert.Contains(
            validation.Errors.Concat(validation.Warnings),
            text => text.Contains("docker.volumes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Guvenlik_kontrolunun_reddettigi_yol_uyari_olarak_bildirilir()
    {
        var editor = new RuleEditor(_temp.Combine("rules.json"));

        // Sürücü kökü: PathGuard reddeder. Kullanıcı bunu kaydetme anında öğrenmeli,
        // silme anında "güvenlik kontrolü reddetti" sürprizi yaşamamalı.
        var validation = await editor.ValidateAsync(Rules(
            """
            {
              "id": "kok.hedef",
              "displayName": "Sürücü kökü",
              "category": "Test",
              "risk": "Safe",
              "path": "C:\\",
              "method": { "type": "ClearDirectoryContents" },
              "safetyRationale": "gerekçe",
              "consequence": "sonuç"
            }
            """));

        Assert.Contains(
            validation.Errors.Concat(validation.Warnings),
            text => text.Contains("kok.hedef", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Desteklenmeyen_sema_surumu_reddedilir()
    {
        var editor = new RuleEditor(_temp.Combine("rules.json"));

        var validation = await editor.ValidateAsync("""{"schemaVersion": 99, "targets": []}""");

        Assert.False(validation.IsValid);
    }

    private static string Rules(string target) => $$"""
        {
          "schemaVersion": 1,
          "targets": [{{target}}]
        }
        """;

    public void Dispose() => _temp.Dispose();
}

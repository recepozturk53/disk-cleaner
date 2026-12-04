using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Rules;

/// <summary>
/// Tek tek onay isteyen hedeflerin kural dosyasındaki güvenliği (plan §5).
/// </summary>
/// <remarks>
/// ★ Bu hedeflerin <c>path</c> alanı, silinecek öğeleri <b>içeren</b> kökü işaret
/// eder; kökün kendisi asla silinmez. Kök bir kullanıcı verisi klasörü ise
/// (<c>.android\avd</c> içinde emülatör diskleri var) kökün tamamına uygulanan bir
/// yöntemin kural dosyasında bulunmaması gerekir: tek bir mantık hatası kullanıcının
/// emülatör verisini silerdi.
/// </remarks>
public sealed class ItemizedRuleSafetyTests
{
    [Fact]
    public async Task ItemizedTargetsNeverUseAMethodThatWipesTheirRoot()
    {
        var ruleSet = await new RuleLoader([new BuiltInRules()]).LoadAsync();

        var itemized = ruleSet.Targets.Where(target => target.ItemizedConsent).ToArray();

        Assert.NotEmpty(itemized);

        // Güvenli olan üç yöntem: ItemPaths (kökü silemez, yalnızca onaylanan alt
        // yolları), ItemCommand (öğe başına araç komutu), KeepVersions (kullanılanı
        // korur). DeleteDirectory/ClearDirectoryContents kökün tamamına uygulanır.
        Assert.All(itemized, target => Assert.True(
            target.Method is CleanupMethod.ItemPaths
                or CleanupMethod.ItemCommand
                or CleanupMethod.KeepVersions,
            $"{target.Id}: tek tek onay isteyen hedef, kökün tamamını silebilecek bir "
            + $"yöntem kullanıyor ({target.Method.GetType().Name}). Onay mantığındaki "
            + "tek bir hata kökü silerdi."));
    }

    [Fact]
    public async Task ItemizedTargetsAreNeverSelectedByDefault()
    {
        var ruleSet = await new RuleLoader([new BuiltInRules()]).LoadAsync();

        // Kullanıcı öğeleri okumadan hiçbir şey işaretlenmiş olmamalı.
        Assert.All(
            ruleSet.Targets.Where(target => target.ItemizedConsent),
            target => Assert.False(target.IsSelectedByDefault, target.Id));
    }

    [Fact]
    public async Task AvdTargetsNeverTouchEmulatorUserData()
    {
        var ruleSet = await new RuleLoader([new BuiltInRules()]).LoadAsync();

        // ★ Oturumda 3,59 GB'lık userdata-qemu.img.qcow2 korundu. Hiçbir kural bu
        // dosyayı veya onu içeren .avd klasörünü doğrudan hedeflemez.
        Assert.All(ruleSet.Targets, target => Assert.All(
            target.Method.AffectedPaths,
            path =>
            {
                Assert.DoesNotContain("userdata", path, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(".avd", path, StringComparison.OrdinalIgnoreCase);
            }));
    }

    [Fact]
    public async Task ItemCommandRequiresAnItemPlaceholder()
    {
        // Yer tutucu olmadan komut her öğe için aynı çalışır; bu tek tek onayın
        // anlamını yok eder ve toplu silmeye dönüşebilir.
        var ruleSet = await LoadAsync("volume prune -f");

        Assert.Empty(ruleSet.Targets);
        Assert.Contains("{item}", Assert.Single(ruleSet.Issues).Reason);
    }

    [Fact]
    public async Task ItemCommandBuildsArgumentsPerItemWithoutShellConcatenation()
    {
        var ruleSet = await LoadAsync("volume rm {item}");
        var method = Assert.IsType<CleanupMethod.ItemCommand>(Assert.Single(ruleSet.Targets).Method);

        Assert.Equal("volume rm my_volume", method.BuildArguments("my_volume"));

        // Hiçbir yol taşımaz: dosya sistemi üzerinden silinmesi mümkün değil.
        Assert.Empty(method.AffectedPaths);
    }

    private static Task<RuleSet> LoadAsync(string arguments)
    {
        var json = $$"""
            {
              "schemaVersion": 1,
              "targets": [
                {
                  "id": "test.itemcommand",
                  "displayName": "Test",
                  "category": "Test",
                  "risk": "Sensitive",
                  "itemizedConsent": true,
                  "method": { "type": "ItemCommand", "exe": "docker", "args": "{{arguments}}" },
                  "safetyRationale": "test",
                  "consequence": "test"
                }
              ]
            }
            """;

        return new RuleLoader([FakeRuleProvider.FromJson("test", json)]).LoadAsync();
    }
}

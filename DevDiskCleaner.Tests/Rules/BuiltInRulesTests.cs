using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Rules;

public sealed class BuiltInRulesTests
{
    private static async Task<RuleSet> LoadBuiltInAsync()
    {
        // Yalnızca gömülü kaynak: test, makinede duran kullanıcı kural dosyasından
        // etkilenmemeli.
        var loader = new RuleLoader([new BuiltInRules()]);

        return await loader.LoadAsync();
    }

    [Fact]
    public async Task BuiltInRulesLoadWithoutIssues()
    {
        var ruleSet = await LoadBuiltInAsync();

        Assert.NotEmpty(ruleSet.Targets);
        Assert.Empty(ruleSet.Issues);
    }

    [Fact]
    public async Task EveryTargetHasSafetyTexts()
    {
        var ruleSet = await LoadBuiltInAsync();

        // Kabul kriteri 8: her hedefin SafetyRationale ve Consequence metni vardır.
        Assert.All(ruleSet.Targets, target =>
        {
            Assert.False(string.IsNullOrWhiteSpace(target.SafetyRationale), target.Id);
            Assert.False(string.IsNullOrWhiteSpace(target.Consequence), target.Id);
        });
    }

    [Fact]
    public async Task TargetIdsAreUnique()
    {
        var ruleSet = await LoadBuiltInAsync();

        Assert.Equal(
            ruleSet.Targets.Count,
            ruleSet.Targets.Select(target => target.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task Phase2ShipsOnlySafeTargets()
    {
        var ruleSet = await LoadBuiltInAsync();

        // Plan §11 Faz 2: gömülü varsayılanlar yalnızca Safe hedefler. Moderate ve
        // Sensitive hedefler detector'lara bağlı olduğu için Faz 4'te eklenir.
        Assert.All(ruleSet.Targets, target => Assert.Equal(RiskLevel.Safe, target.Risk));
    }

    [Fact]
    public async Task BrowserTargetsNeverPointAtProfileRoot()
    {
        var ruleSet = await LoadBuiltInAsync();

        var browserTargets = ruleSet.Targets
            .Where(target => target.Category.Contains("Tarayıcı", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(browserTargets);

        // Plan §5: tarayıcı hedefleri SADECE Cache/Code Cache/GPUCache/ShaderCache
        // alt yollarını işaret eder. Profil kökü şifre, çerez ve oturum belirteci içerir.
        string[] allowedLeaves = ["Cache", "Code Cache", "GPUCache", "ShaderCache"];

        Assert.All(browserTargets, target =>
            Assert.All(target.Method.AffectedPaths, path =>
            {
                var leaf = Path.GetFileName(path);
                Assert.Contains(leaf, allowedLeaves);
                Assert.DoesNotContain("User Data" + Path.DirectorySeparatorChar + "Default\"", path);
            }));
    }

    [Fact]
    public async Task NoTargetTouchesProtectedUserFolders()
    {
        var ruleSet = await LoadBuiltInAsync();

        string[] forbidden =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows)
        ];

        // Hiçbir gömülü hedef korunan bir klasörün KENDİSİ olmamalı: PathGuard bunu
        // zaten reddeder, ama kural dosyasında böyle bir satırın hiç bulunmaması gerekir.
        Assert.All(ruleSet.Targets, target =>
            Assert.All(target.Method.AffectedPaths, path =>
                Assert.DoesNotContain(
                    path,
                    forbidden.Where(folder => !string.IsNullOrWhiteSpace(folder)),
                    StringComparer.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task ToolCommandIsPreferredForPackageCaches()
    {
        var ruleSet = await LoadBuiltInAsync();

        // Plan §8: aracın kendi komutu her zaman elle silmeye tercih edilir.
        var uvCache = Assert.Single(ruleSet.Targets.Where(target => target.Id == "uv.cache"));
        var method = Assert.IsType<CleanupMethod.ToolCommand>(uvCache.Method);

        Assert.Equal("uv", method.Exe);
        Assert.NotNull(method.Fallback);
    }

    [Fact]
    public async Task EveryTargetHasAtLeastOneAffectedPath()
    {
        var ruleSet = await LoadBuiltInAsync();

        // Yolu olmayan hedef taranamaz ve kapsama (RuleScope) katkı vermez.
        Assert.All(ruleSet.Targets, target => Assert.NotEmpty(target.Method.AffectedPaths));
    }

    [Fact]
    public void RawJsonIsReadable()
    {
        var json = BuiltInRules.ReadRawJson();

        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
    }
}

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
    public async Task RiskierThanSafeTargetsAlwaysRequireADetector()
    {
        var ruleSet = await LoadBuiltInAsync();

        // Faz 4 Moderate/Sensitive hedefleri getirdi: hangi NDK sürümünün
        // kullanıldığını, hangi imajın bir AVD'ye bağlı olduğunu bilmeden silmek veri
        // veya build kaybı demek (plan §5). Bu yüzden kullanıcı araçlarına ait riskli
        // hedefler tespite bağlıdır.
        //
        // Faz 5'in yönetici hedefleri (plan §9) tek istisnadır ve başka bir kapıdan
        // geçer: tespit edilecek "kullanılan sürüm" yok, bunun yerine ayrı
        // yükseltilmiş süreç + UAC istemi + varsayılan işaretsizlik korur. Bu yüzden
        // koşul "detector VEYA yükseltme gerektiren, varsayılan kapalı hedef".
        Assert.All(
            ruleSet.Targets.Where(target => target.Risk != RiskLevel.Safe),
            target => Assert.True(
                !string.IsNullOrWhiteSpace(target.Detector)
                    || (target.RequiresElevation && !target.EnabledByDefault),
                $"{target.Id}: Safe olmayan hedefin ne detector'ı var ne de "
                + "varsayılan kapalı bir yönetici hedefi"));
    }

    [Fact]
    public async Task ElevatedTargetsAreNeverSelectedByDefaultAndSayWhyAdminIsNeeded()
    {
        var ruleSet = await LoadBuiltInAsync();

        var elevated = ruleSet.Targets.Where(target => target.RequiresElevation).ToArray();

        // Faz 5 yönetici hedefleri getirdi; hiçbiri sessizce seçili gelmez.
        Assert.NotEmpty(elevated);

        Assert.All(elevated, target =>
        {
            Assert.False(target.IsSelectedByDefault, target.Id);

            // Kullanıcı neden UAC istemi göreceğini hedefin metninden anlamalı.
            Assert.Contains("Yönetici izni istenir", target.Consequence, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task IrreversibleComponentStoreResetIsSensitiveAndWarnsLoudly()
    {
        var ruleSet = await LoadBuiltInAsync();

        var reset = Assert.Single(
            ruleSet.Targets.Where(target => target.Id == "windows.component-store-reset"));

        // Plan §12: DISM /ResetBase geri alınamaz, varsayılan olmaz, yalnızca açık
        // onayla çalışır — ve "geri alınamaz" uyarısı metinde açıkça yazılı olmalı.
        Assert.Equal(RiskLevel.Sensitive, reset.Risk);
        Assert.True(reset.RequiresExplicitConsent);
        Assert.True(reset.RequiresElevation);
        Assert.False(reset.EnabledByDefault);
        Assert.False(reset.IsSelectedByDefault);
        Assert.Contains("GERİ ALINAMAZ", reset.Consequence, StringComparison.Ordinal);

        // Araç komutu kullanılır; klasörü elle silmeye fallback YOK (WinSxS'e elle
        // dokunmak sistemi bozar).
        var method = Assert.IsType<CleanupMethod.ToolCommand>(reset.Method);

        Assert.Equal("dism.exe", method.Exe);
        Assert.Null(method.Fallback);
        Assert.Null(method.MeasuredPath);
    }

    [Fact]
    public async Task WindowsTempClearsContentsButNeverTheWindowsFolderItself()
    {
        var ruleSet = await LoadBuiltInAsync();

        var temp = Assert.Single(ruleSet.Targets.Where(target => target.Id == "windows.temp"));
        var method = Assert.IsType<CleanupMethod.ClearDirectoryContents>(temp.Method);

        // Plan §8: önbellek/geçici hedeflerde klasör bırakılır, içi boşaltılır.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        Assert.NotEqual(windows, method.Path, StringComparer.OrdinalIgnoreCase);
        Assert.StartsWith(windows, method.Path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.DirectorySeparatorChar + "Temp", method.Path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SensitiveTargetsAreNeverSelectedByDefault()
    {
        var ruleSet = await LoadBuiltInAsync();

        // Kabul kriteri 7.
        Assert.All(
            ruleSet.Targets.Where(target => target.Risk == RiskLevel.Sensitive),
            target =>
            {
                Assert.False(target.IsSelectedByDefault, target.Id);
                Assert.True(target.NeedsExplicitConsent, target.Id);
            });
    }

    [Fact]
    public async Task DockerVolumesAreItemizedAndNeverPruned()
    {
        var ruleSet = await LoadBuiltInAsync();

        var volumes = Assert.Single(ruleSet.Targets.Where(target => target.Id == "docker.volumes"));

        // ★ Plan §5: oturumda "kullanılmıyor" görünen 36 volume'den bazıları gerçek
        // veritabanı verisiydi. Bu hedef toplu silinemez.
        Assert.Equal(RiskLevel.Sensitive, volumes.Risk);
        Assert.True(volumes.ItemizedConsent);

        var method = Assert.IsType<CleanupMethod.ItemCommand>(volumes.Method);

        Assert.Contains(CleanupMethod.ItemCommand.ItemPlaceholder, method.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("prune", method.Arguments, StringComparison.OrdinalIgnoreCase);

        // Hiçbir Docker hedefi volume prune çağırmamalı.
        Assert.All(
            ruleSet.Targets.Where(target => target.Category == "Docker"),
            target => Assert.False(
                target.Method is CleanupMethod.ToolCommand command
                && command.Arguments.Contains("volume", StringComparison.OrdinalIgnoreCase)
                && command.Arguments.Contains("prune", StringComparison.OrdinalIgnoreCase),
                $"{target.Id}: docker volume prune kullanılmaz"));
    }

    [Fact]
    public async Task DockerTargetsNeverTouchVirtualDiskFiles()
    {
        var ruleSet = await LoadBuiltInAsync();

        // Plan §5: elle .vhdx silmek yasak — bozulma riski. Docker hedefleri
        // yalnızca Docker'ın kendi komutlarıyla çalışır.
        Assert.All(
            ruleSet.Targets.Where(target => target.Category == "Docker"),
            target =>
            {
                Assert.True(
                    target.Method is CleanupMethod.ToolCommand or CleanupMethod.ItemCommand,
                    $"{target.Id}: Docker hedefi komutla çalışmalı");

                Assert.All(target.Method.AffectedPaths, path => Assert.DoesNotContain(
                    ".vhdx",
                    path,
                    StringComparison.OrdinalIgnoreCase));
            });
    }

    [Fact]
    public async Task AndroidNdkTargetKeepsVersionsInsteadOfDeletingRoot()
    {
        var ruleSet = await LoadBuiltInAsync();

        var ndk = Assert.Single(ruleSet.Targets.Where(target => target.Id == "android.ndk"));

        // ★ Kabul kriteri 6: sürüm seçimi detector'a ait. Hedef kökü doğrudan silen
        // bir yöntem kullanırsa kullanımdaki sürüm de giderdi.
        Assert.IsType<CleanupMethod.KeepVersions>(ndk.Method);
        Assert.Equal("AndroidSdk", ndk.Detector);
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

        // Yolu olmayan hedef taranamaz ve kapsama (RuleScope) katkı vermez — bu
        // yüzden dosya silen her hedefin en az bir yolu olmalı. Komutla çalışan
        // hedefler (Docker) bilinçli olarak yolsuzdur: Docker'ın verisi .vhdx içinde
        // ve ona elle dokunmak yasak (plan §5), silme işini Docker'ın kendisi yapar.
        Assert.All(
            ruleSet.Targets.Where(target => target.Method
                is not (CleanupMethod.ToolCommand or CleanupMethod.ItemCommand)),
            target => Assert.NotEmpty(target.Method.AffectedPaths));
    }

    [Fact]
    public void RawJsonIsReadable()
    {
        var json = BuiltInRules.ReadRawJson();

        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
    }
}

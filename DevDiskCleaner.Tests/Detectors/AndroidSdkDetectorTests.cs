using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Plan §5 ve kabul kriteri 6: NDK koruma mantığı projenin gerçek gereksinimini
/// korur, "en yeni sürüm" heuristiği kullanılmaz.
/// </summary>
public sealed class AndroidSdkDetectorTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly AndroidFixture _android;

    public AndroidSdkDetectorTests()
    {
        _android = new AndroidFixture(_temp);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task KeepsVersionFromGradleEvenWhenANewerOneIsInstalled()
    {
        // ★ Oturumun senaryosu: proje 27.1 istiyor, kurulu en yeni sürüm 28.2.
        var ndkRoot = _android.CreateNdkVersions("27.1.12297006", "28.2.13676358");
        _android.CreateProjectWithLiteralNdk("app", "27.1.12297006");

        var result = await DetectAsync(NdkTarget(ndkRoot));

        Assert.True(result.IsActionable);
        Assert.Equal(["27.1.12297006"], result.KeepVersions);

        // "En yeni sürümü tut" olsaydı 28.2 korunup 27.1 silinir, build kırılırdı.
        Assert.DoesNotContain("28.2.13676358", result.KeepVersions);
    }

    [Fact]
    public async Task ResolvesVersionFromReactAndroidPropertiesWhenGradleUsesAnExpression()
    {
        var ndkRoot = _android.CreateNdkVersions("26.1.10909125", "27.1.12297006");
        _android.CreateProjectWithReactAndroidProperties("rn-app", "27.1.12297006");

        var result = await DetectAsync(NdkTarget(ndkRoot));

        Assert.Equal(["27.1.12297006"], result.KeepVersions);
    }

    [Fact]
    public async Task DerivesVersionFromReactNativeVersionWhenNothingElseSaysIt()
    {
        var ndkRoot = _android.CreateNdkVersions("23.1.7779620", "27.1.12297006");
        _android.CreateProjectWithReactNativeVersion("expo-app", "0.83.1");

        var result = await DetectAsync(NdkTarget(ndkRoot));

        // Gömülü eşleme: RN 0.83 → NDK 27.1.12297006 (oturumdaki gerçek değer).
        Assert.Equal(["27.1.12297006"], result.KeepVersions);
        Assert.Contains("0.83.1", result.Note);
    }

    [Fact]
    public async Task UnionOfAllProjectsIsKept()
    {
        // Plan §5: birden fazla proje varsa hepsinin gereksinimi toplanır.
        var ndkRoot = _android.CreateNdkVersions("23.1.7779620", "26.1.10909125", "27.1.12297006");
        _android.CreateProjectWithLiteralNdk("old-app", "23.1.7779620");
        _android.CreateProjectWithLiteralNdk("new-app", "27.1.12297006");

        var result = await DetectAsync(NdkTarget(ndkRoot));

        Assert.Equal(
            ["23.1.7779620", "27.1.12297006"],
            result.KeepVersions.OrderBy(version => version, StringComparer.Ordinal));

        // Hiçbir projenin istemediği 26.1 korunmaz.
        Assert.DoesNotContain("26.1.10909125", result.KeepVersions);
    }

    [Fact]
    public async Task NoProjectFoundMeansNothingIsDeleted()
    {
        // ★ Kabul kriteri 6'nın diğer yüzü: gereksinim türetilemezse "en yeniyi tut"
        // varsayımı yapılmaz, hiçbir sürüm silinmez.
        var ndkRoot = _android.CreateNdkVersions("27.1.12297006", "28.2.13676358");
        Directory.CreateDirectory(_android.ProjectsRoot);

        var result = await DetectAsync(NdkTarget(ndkRoot));

        Assert.False(result.IsActionable);
        Assert.Equal(DetectionStatus.Inconclusive, result.Status);
        Assert.Empty(result.KeepVersions);
    }

    [Fact]
    public async Task RequiredVersionNotInstalledMeansNothingIsDeleted()
    {
        // Gereken sürüm kurulu değilse tespit doğrulanamıyor: başka bir sürümü
        // silmek riskli.
        var ndkRoot = _android.CreateNdkVersions("28.2.13676358");
        _android.CreateProjectWithLiteralNdk("app", "27.1.12297006");

        var result = await DetectAsync(NdkTarget(ndkRoot));

        Assert.False(result.IsActionable);
        Assert.Contains("27.1.12297006", result.Note);
    }

    [Fact]
    public async Task MissingNdkRootIsNotInstalledNotUnmeasurable()
    {
        var result = await DetectAsync(NdkTarget(_temp.Combine("sdk", "ndk")));

        // "Yok" ile "ölçemedim" ayrı: bu hedef gerçekten yok.
        Assert.Equal(DetectionStatus.NotInstalled, result.Status);
        Assert.True(result.IsMeasurementReliable);
    }

    [Fact]
    public async Task UnusedSystemImageIsListedAndUsedOneIsNot()
    {
        var root = _android.CreateSystemImages(
            "android-34/google_apis/x86_64",
            "android-36/google_apis/x86_64");

        _android.CreateAvd("Pixel_8", "android-36/google_apis/x86_64");

        var result = await DetectAsync(ImageTarget(root));

        var item = Assert.Single(result.Items);

        // Oturumdaki durum: android-34 hiçbir AVD'ye bağlı değildi (4,16 GB).
        Assert.Equal("android-34/google_apis/x86_64", item.Id);
        Assert.True(item.IsSizeKnown);
    }

    [Fact]
    public async Task ImageVariantNamesMustMatchExactly()
    {
        // ★ Plan §5: google_apis ≠ google_apis_playstore. Gevşek bir eşleşme
        // kullanımda olan imajı "kullanılmıyor" sanıp silerdi.
        var root = _android.CreateSystemImages(
            "android-36/google_apis/x86_64",
            "android-36/google_apis_playstore/x86_64");

        _android.CreateAvd("Pixel_8", "android-36/google_apis_playstore/x86_64");

        var result = await DetectAsync(ImageTarget(root));

        var item = Assert.Single(result.Items);

        Assert.Equal("android-36/google_apis/x86_64", item.Id);
    }

    [Fact]
    public async Task UnreadableAvdConfigBlocksAllImageDeletion()
    {
        // ★ Bir AVD'nin config.ini'si okunamıyorsa hangi imajı kullandığı bilinmez;
        // o imajı silmek emülatörü bozar.
        var root = _android.CreateSystemImages("android-34/google_apis/x86_64");

        _android.CreateAvd("Broken", systemImage: null);

        var result = await DetectAsync(ImageTarget(root));

        Assert.False(result.IsActionable);
        Assert.Empty(result.Items);
        Assert.Contains("Broken", result.Note);
    }

    [Fact]
    public async Task NoAvdAtAllBlocksImageDeletion()
    {
        var root = _android.CreateSystemImages("android-34/google_apis/x86_64");
        Directory.CreateDirectory(_android.AvdRoot);

        var result = await DetectAsync(ImageTarget(root));

        // AVD yokluğu ile AVD klasörünü okuyamamak ayırt edilemez: silinmez.
        Assert.False(result.IsActionable);
    }

    [Fact]
    public async Task SnapshotsAreOfferedButUserDataNeverIs()
    {
        _android.CreateAvd("Pixel_8", "android-36/google_apis/x86_64");
        var (snapshot, userData) = _android.AddSnapshotAndUserData("Pixel_8", "default_boot");

        var result = await DetectAsync(SnapshotTarget());

        var item = Assert.Single(result.Items);

        Assert.Equal(snapshot, item.Path);

        // ★ Oturumda 3,59 GB'lık userdata korundu, 2,01 GB snapshot silindi.
        Assert.All(result.Items, listed => Assert.NotEqual(userData, listed.Path));
        Assert.Contains("userdata-qemu", result.Note);
        Assert.True(File.Exists(userData));
    }

    [Fact]
    public async Task UnknownTargetIdIsInconclusiveNotDeletable()
    {
        // Detector tanımadığı hedefi serbest bırakmaz: bu bir yapılandırma hatası
        // ve silmeyle sonuçlanmamalı.
        var result = await DetectAsync(NdkTarget(_temp.Root) with { Id = "android.mystery" });

        Assert.False(result.IsActionable);
    }

    private Task<DetectionResult> DetectAsync(CleanupTarget target)
        => new AndroidSdkDetector([_android.ProjectsRoot], _android.AvdRoot)
            .DetectAsync(target);

    private static CleanupTarget NdkTarget(string ndkRoot) => new()
    {
        Id = "android.ndk",
        DisplayName = "NDK",
        Category = "Android SDK",
        Risk = RiskLevel.Moderate,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = "AndroidSdk",
        Method = new CleanupMethod.KeepVersions(ndkRoot)
    };

    private static CleanupTarget ImageTarget(string root) => new()
    {
        Id = "android.system-images",
        DisplayName = "system-images",
        Category = "Android SDK",
        Risk = RiskLevel.Moderate,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = "AndroidSdk",
        ItemizedConsent = true,
        Method = new CleanupMethod.ItemPaths(root)
    };

    private static CleanupTarget SnapshotTarget() => new()
    {
        Id = "android.avd.snapshots",
        DisplayName = "snapshots",
        Category = "Android SDK",
        Risk = RiskLevel.Moderate,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = "AndroidSdk",
        ItemizedConsent = true,
        Method = new CleanupMethod.ItemPaths("ignored")
    };
}

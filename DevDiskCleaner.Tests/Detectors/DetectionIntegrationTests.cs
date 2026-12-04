using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Execution;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Tespitin plandan yürütmeye kadar taşınması (plan §5 + §8): detector ne derse
/// silme ona uyar. Hiçbir test gerçek sistem yolunu silmez; guard'ın kapsamı her
/// zaman geçici ağaç.
/// </summary>
public sealed class DetectionIntegrationTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly AndroidFixture _android;

    public DetectionIntegrationTests()
    {
        _android = new AndroidFixture(_temp);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task UnusedNdkVersionsAreDeletedAndTheRequiredOneSurvives()
    {
        // ★ Faz 4'ün asıl çıktısı: Faz 3'te bu hedef hep atlanıyordu.
        var ndkRoot = _android.CreateNdkVersions("27.1.12297006", "28.2.13676358");
        _android.CreateProjectWithLiteralNdk("app", "27.1.12297006");

        var report = await RunAsync(NdkTarget(ndkRoot));
        var result = Assert.Single(report.Results);

        Assert.Equal(CleanupOutcome.Succeeded, result.Outcome);
        Assert.True(Directory.Exists(Path.Combine(ndkRoot, "27.1.12297006")));
        Assert.False(Directory.Exists(Path.Combine(ndkRoot, "28.2.13676358")));

        // Korunan sürüm rapora ve günlüğe yazılır.
        Assert.Contains("27.1.12297006", result.Detail);
    }

    [Fact]
    public async Task UndetectableNdkRequirementDeletesNothing()
    {
        // ★ Kabul kriteri 6: gereksinim türetilemezse hiçbir sürüm silinmez.
        var ndkRoot = _android.CreateNdkVersions("27.1.12297006", "28.2.13676358");
        Directory.CreateDirectory(_android.ProjectsRoot);

        var report = await RunAsync(NdkTarget(ndkRoot));
        var result = Assert.Single(report.Results);

        Assert.Equal(CleanupOutcome.Skipped, result.Outcome);
        Assert.Equal(0, result.FreedBytes);
        Assert.True(Directory.Exists(Path.Combine(ndkRoot, "27.1.12297006")));
        Assert.True(Directory.Exists(Path.Combine(ndkRoot, "28.2.13676358")));
    }

    [Fact]
    public async Task OnlyApprovedSystemImagesAreDeleted()
    {
        var root = _android.CreateSystemImages(
            "android-33/google_apis/x86_64",
            "android-34/google_apis/x86_64",
            "android-36/google_apis/x86_64");

        _android.CreateAvd("Pixel_8", "android-36/google_apis/x86_64");

        var target = ImageTarget(root);
        var plan = await BuildPlanAsync(target);
        var scanned = Assert.Single(plan.PresentTargets);

        // Detector iki kullanılmayan imaj buldu; kullanıcı yalnızca birini onaylıyor.
        Assert.Equal(2, scanned.Items.Count);
        Assert.True(scanned.NeedsItemizedConsent);

        var report = await ExecuteAsync(new CleanupSelection(
            [scanned],
            approvedItems: new Dictionary<string, IReadOnlySet<string>>
            {
                ["android.system-images"] = new HashSet<string> { "android-33/google_apis/x86_64" }
            }));

        Assert.Equal(CleanupOutcome.Succeeded, Assert.Single(report.Results).Outcome);

        // Onaylanan imaj silindi; onaylanmayan ve kullanımda olan durur.
        // ★ Silme ABI klasörü düzeyinde: aynı API seviyesi altındaki kardeş varyant
        // (google_apis_playstore) kullanımda olabilir, bu yüzden üst klasör
        // silinmez — boş kalan kabuk kasıtlı.
        Assert.False(Directory.Exists(Path.Combine(root, "android-33", "google_apis", "x86_64")));
        Assert.True(Directory.Exists(Path.Combine(root, "android-34", "google_apis", "x86_64")));
        Assert.True(Directory.Exists(Path.Combine(root, "android-36", "google_apis", "x86_64")));
    }

    [Fact]
    public async Task ItemizedTargetWithNoApprovalIsNotExecutedAtAll()
    {
        // ★ "Hedefi işaretledim" tek başına "içindeki her şeyi sil" demek değil.
        var root = _android.CreateSystemImages("android-34/google_apis/x86_64");
        _android.CreateAvd("Pixel_8", "android-36/google_apis/x86_64");

        var target = ImageTarget(root);
        var plan = await BuildPlanAsync(target);
        var scanned = Assert.Single(plan.PresentTargets);

        var selection = new CleanupSelection([scanned]);

        // Onaysız öğe kalmadığı için hedef seçimden düşer: yürütülecek iş yok.
        Assert.Empty(selection.Targets);
        Assert.False(selection.IsApproved);
        Assert.True(Directory.Exists(Path.Combine(root, "android-34")));
    }

    [Fact]
    public async Task ApprovingAnItemTheDetectorNeverFoundDeletesNothing()
    {
        // ★ UI'dan veya kural dosyasından gelen bir ad, diskte doğrulanmamış bir
        // öğeyi silmeye yetmez.
        var root = _android.CreateSystemImages("android-34/google_apis/x86_64");
        _android.CreateAvd("Pixel_8", "android-36/google_apis/x86_64");

        var target = ImageTarget(root);
        var plan = await BuildPlanAsync(target);
        var scanned = Assert.Single(plan.PresentTargets);

        var selection = new CleanupSelection(
            [scanned],
            approvedItems: new Dictionary<string, IReadOnlySet<string>>
            {
                ["android.system-images"] = new HashSet<string> { "android-99/uydurma/x86_64" }
            });

        Assert.Empty(selection.ApprovedItemsFor(scanned));
        Assert.Empty(selection.Targets);
        Assert.True(Directory.Exists(Path.Combine(root, "android-34")));
    }

    [Fact]
    public async Task ItemizedRootSurvivesEvenWhenTheConsentFlagIsLost()
    {
        // ★ Savunma derinliği: kural `itemizedConsent` demeyi atlasa bile (ya da
        // kullanıcı kuralı onu kapatsa bile) kök silinmez. ItemPaths yöntemi kökün
        // tamamına uygulanamaz; AVD kökü emülatör disklerini içerir.
        _android.CreateAvd("Pixel_8", "android-36/google_apis/x86_64");
        var (snapshot, userData) = _android.AddSnapshotAndUserData("Pixel_8", "default_boot");

        var target = SnapshotTarget() with { ItemizedConsent = false };
        var plan = await BuildPlanAsync(target);
        var scanned = Assert.Single(plan.PresentTargets);

        var report = await ExecuteAsync(new CleanupSelection([scanned]));
        var result = Assert.Single(report.Results);

        Assert.Equal(CleanupOutcome.Skipped, result.Outcome);

        // Hiçbir şey silinmedi: ne snapshot, ne kullanıcı verisi, ne AVD klasörü.
        Assert.True(Directory.Exists(snapshot));
        Assert.True(File.Exists(userData));
        Assert.True(Directory.Exists(_android.AvdRoot));
    }

    [Fact]
    public async Task ApprovedSnapshotIsDeletedAndEmulatorUserDataSurvives()
    {
        _android.CreateAvd("Pixel_8", "android-36/google_apis/x86_64");
        var (snapshot, userData) = _android.AddSnapshotAndUserData("Pixel_8", "default_boot");

        var target = SnapshotTarget();
        var plan = await BuildPlanAsync(target);
        var scanned = Assert.Single(plan.PresentTargets);

        var item = Assert.Single(scanned.Items);

        var report = await ExecuteAsync(new CleanupSelection(
            [scanned],
            approvedItems: new Dictionary<string, IReadOnlySet<string>>
            {
                ["android.avd.snapshots"] = new HashSet<string> { item.Id }
            }));

        Assert.Equal(CleanupOutcome.Succeeded, Assert.Single(report.Results).Outcome);

        // ★ Oturumda korunan dosya: 3,59 GB userdata-qemu.img.qcow2.
        Assert.False(Directory.Exists(snapshot));
        Assert.True(File.Exists(userData));
    }

    [Fact]
    public async Task UnavailableDetectorMakesTheTargetUnmeasurableNotEmpty()
    {
        // ★ Kabul kriteri 5: Docker kapalıyken plan "0 B" demez.
        var runner = new FakeCommandRunner().WhenOk("info", string.Empty);
        var target = DockerCacheTarget();

        var plan = await BuildPlanAsync(target, new DetectorRegistry([new DockerDetector(runner)]));
        var scanned = Assert.Single(plan.PresentTargets);

        Assert.False(scanned.IsMeasurementReliable);
        Assert.False(scanned.IsSelectedByDefault);
        Assert.Contains(scanned, plan.UnreliableTargets);
        Assert.Contains("Docker", scanned.DetectionNote);

        // ★ Sebep doğru olmalı: "Docker kapalı" ile "dosya kilitli" farklı eylem
        // gerektirir (Docker'ı açmak / süreci kapatmak). Kilitlilik diye raporlamak
        // kullanıcıyı yanlış işe yönlendirir.
        Assert.Equal(ScanStatus.DetectionFailed, scanned.Status);
        Assert.NotEqual(ScanStatus.Locked, scanned.Status);
    }

    [Fact]
    public async Task MissingToolIsReportedAsNotFoundAndNeverListed()
    {
        var runner = new FakeCommandRunner
        {
            Default = new CommandResult(false, -1, "'docker' çalıştırılamadı")
        };

        var plan = await BuildPlanAsync(
            DockerCacheTarget(),
            new DetectorRegistry([new DockerDetector(runner)]));

        // Kurulu olmayan araç kullanıcıya hiç gösterilmez (NotFound listelenmez).
        Assert.Empty(plan.PresentTargets);
    }

    [Fact]
    public async Task ApprovedDockerVolumesAreRemovedOneByOneWithoutPrune()
    {
        var runner = new FakeCommandRunner()
            .WhenOk("info", "27.3.1")
            .WhenOk("volume ls", "keep_me_db\nthrowaway_cache")
            .WhenOk("system df", """{"Volumes":[{"Name":"throwaway_cache","Size":"200MB"}]}""")
            .WhenOk("volume rm", "throwaway_cache");

        var target = VolumeTarget();
        var registry = new DetectorRegistry([new DockerDetector(runner)]);
        var plan = await BuildPlanAsync(target, registry);
        var scanned = Assert.Single(plan.PresentTargets);

        var report = await ExecuteAsync(new CleanupSelection(
            [scanned],
            typedConfirmation: CleanupSelection.RequiredConfirmationWord,
            approvedItems: new Dictionary<string, IReadOnlySet<string>>
            {
                ["docker.volumes"] = new HashSet<string> { "throwaway_cache" }
            }),
            runner);

        Assert.Equal(CleanupOutcome.Succeeded, Assert.Single(report.Results).Outcome);

        // Yalnızca onaylanan volume için komut çalıştı; prune hiç kullanılmadı.
        Assert.Contains("docker volume rm throwaway_cache", runner.Invocations);
        Assert.DoesNotContain("docker volume rm keep_me_db", runner.Invocations);
        Assert.All(runner.Invocations, invocation => Assert.DoesNotContain(
            "prune",
            invocation,
            StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SensitiveVolumeTargetStillNeedsTheTypedWord()
    {
        var runner = new FakeCommandRunner()
            .WhenOk("info", "27.3.1")
            .WhenOk("volume ls", "throwaway_cache")
            .WhenOk("system df", "{}");

        var plan = await BuildPlanAsync(VolumeTarget(), new DetectorRegistry([new DockerDetector(runner)]));
        var scanned = Assert.Single(plan.PresentTargets);

        var approvals = new Dictionary<string, IReadOnlySet<string>>
        {
            ["docker.volumes"] = new HashSet<string> { "throwaway_cache" }
        };

        // Kabul kriteri 7: öğe onayı yazılı onayın yerine geçmez.
        Assert.False(new CleanupSelection([scanned], approvedItems: approvals).IsApproved);
        Assert.False(scanned.IsSelectedByDefault);

        Assert.True(new CleanupSelection(
            [scanned],
            CleanupSelection.RequiredConfirmationWord,
            approvedItems: approvals).IsApproved);
    }

    private async Task<CleanupPlan> BuildPlanAsync(
        CleanupTarget target,
        DetectorRegistry? registry = null)
    {
        var builder = new PlanBuilder(
            new DirectoryScanner(new Win32DiskUsageReader()),
            maxParallelTargets: 1,
            registry ?? AndroidRegistry());

        return await builder.BuildAsync(new RuleSet([target], []));
    }

    private async Task<ExecutionReport> RunAsync(CleanupTarget target)
    {
        var plan = await BuildPlanAsync(target);

        return await ExecuteAsync(new CleanupSelection(plan.PresentTargets));
    }

    private async Task<ExecutionReport> ExecuteAsync(
        CleanupSelection selection,
        ICommandRunner? runner = null)
    {
        // ★ Guard'ın kapsamı yalnızca geçici ağaç: hiçbir test gerçek sistem yolunu
        // silemez.
        var guard = new PathGuard(new RuleScope([_temp.Root]));
        var usage = new Win32DiskUsageReader();

        var cleanupRunner = new CleanupRunner(
            new FileSystemExecutor(guard, usage),
            // Gerçek docker çağrılmaz: sahte çalıştırıcı verilmezse komut hedefi yok.
            runner ?? new FakeCommandRunner(),
            new PreflightChecks(guard, new FakeLockDetector()),
            new ExecutionJournal(_temp.Combine("journal.jsonl")),
            new FakeFreeSpaceReader());

        return await cleanupRunner.ExecuteAsync(selection);
    }

    private DetectorRegistry AndroidRegistry()
        => new([new AndroidSdkDetector([_android.ProjectsRoot], _android.AvdRoot)]);

    private static CleanupTarget NdkTarget(string ndkRoot) => new()
    {
        Id = "android.ndk",
        DisplayName = "Kullanılmayan NDK sürümleri",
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
        DisplayName = "Kullanılmayan system-image'lar",
        Category = "Android SDK",
        Risk = RiskLevel.Moderate,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = "AndroidSdk",
        ItemizedConsent = true,
        EnabledByDefault = false,
        Method = new CleanupMethod.ItemPaths(root)
    };

    private CleanupTarget SnapshotTarget() => new()
    {
        Id = "android.avd.snapshots",
        DisplayName = "Emülatör snapshot'ları",
        Category = "Android SDK",
        Risk = RiskLevel.Moderate,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = "AndroidSdk",
        ItemizedConsent = true,
        EnabledByDefault = false,
        Method = new CleanupMethod.ItemPaths(_android.AvdRoot)
    };

    private static CleanupTarget DockerCacheTarget() => new()
    {
        Id = "docker.builder-cache",
        DisplayName = "Docker build önbelleği",
        Category = "Docker",
        Risk = RiskLevel.Safe,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = "Docker",
        Method = new CleanupMethod.ToolCommand("docker", "builder prune -af", null, null)
    };

    private static CleanupTarget VolumeTarget() => new()
    {
        Id = "docker.volumes",
        DisplayName = "Docker volume'leri",
        Category = "Docker",
        Risk = RiskLevel.Sensitive,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = "Docker",
        ItemizedConsent = true,
        RequiresExplicitConsent = true,
        EnabledByDefault = false,
        Method = new CleanupMethod.ItemCommand("docker", "volume rm {item}")
    };
}

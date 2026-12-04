using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Plan §5, §6: kural "şunu tespit et" diyorsa ve tespit yapılamıyorsa hedef
/// silinmez. Tanınmayan detector adı "detector gerekmiyor" anlamına gelmez.
/// </summary>
public sealed class DetectorRegistryTests
{
    [Fact]
    public async Task TargetWithoutDetectorNeedsNoDetection()
    {
        var result = await DetectorRegistry.Empty.InspectAsync(Target(detector: null));

        // null: "tespit gerekmiyor" — "tespit başarısız" değil. Hedef Faz 2-3'teki
        // gibi doğrudan taranır ve silinir.
        Assert.Null(result);
    }

    [Fact]
    public async Task UnknownDetectorNameBlocksDeletion()
    {
        // ★ Alternatifi — "detector yok, o zaman doğrudan sil" — kuralın güvenlik
        // amacını tersine çevirirdi.
        var result = await DetectorRegistry.Empty.InspectAsync(Target("YokBöyleBirSey"));

        Assert.NotNull(result);
        Assert.False(result.IsActionable);
        Assert.Equal(DetectionStatus.Inconclusive, result.Status);
        Assert.Contains("YokBöyleBirSey", result.Note);
    }

    [Fact]
    public async Task DetectorNameMatchIsCaseInsensitive()
    {
        var registry = new DetectorRegistry([new StubDetector("Docker", DetectionResult.Detected("ok"))]);

        var result = await registry.InspectAsync(Target("docker"));

        Assert.NotNull(result);
        Assert.True(result.IsActionable);
    }

    [Fact]
    public async Task ThrowingDetectorBlocksDeletionButDoesNotPropagate()
    {
        // Bir detector'ın hatası taramayı durdurmaz (plan §4), ama hedefi de serbest
        // bırakmaz.
        var registry = new DetectorRegistry([new ThrowingDetector()]);

        var result = await registry.InspectAsync(Target("Patlayan"));

        Assert.NotNull(result);
        Assert.False(result.IsActionable);
        Assert.Equal(DetectionStatus.Unavailable, result.Status);
        Assert.Contains("disk okunamadı", result.Note);
    }

    [Fact]
    public async Task CancellationIsNotSwallowed()
    {
        var registry = new DetectorRegistry([new CancellingDetector()]);

        // İptal, "tespit başarısız" diye yutulmaz: çağıran iptali görmeli.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => registry.InspectAsync(Target("İptal")));
    }

    [Fact]
    public void DefaultRegistryCoversEveryDetectorNameUsedByBuiltInRules()
    {
        var registry = DetectorRegistry.CreateDefault(new FakeCommandRunner());

        foreach (var name in new[]
        {
            "AndroidSdk", "Docker", "PythonToolchain", "NodeToolchain", "Ide", "GenericCache", "Browser"
        })
        {
            Assert.NotNull(registry.Find(name));
        }
    }

    private static CleanupTarget Target(string? detector) => new()
    {
        Id = "test.target",
        DisplayName = "Test",
        Category = "Test",
        Risk = RiskLevel.Safe,
        SafetyRationale = "test",
        Consequence = "test",
        Detector = detector,
        Method = new CleanupMethod.ClearDirectoryContents(@"C:\yok\böyle\bir\yol")
    };

    private sealed class StubDetector(string name, DetectionResult result) : IToolDetector
    {
        public string Name => name;

        public Task<DetectionResult> DetectAsync(CleanupTarget target, CancellationToken ct = default)
            => Task.FromResult(result);
    }

    private sealed class ThrowingDetector : IToolDetector
    {
        public string Name => "Patlayan";

        public Task<DetectionResult> DetectAsync(CleanupTarget target, CancellationToken ct = default)
            => throw new IOException("disk okunamadı");
    }

    private sealed class CancellingDetector : IToolDetector
    {
        public string Name => "İptal";

        public Task<DetectionResult> DetectAsync(CleanupTarget target, CancellationToken ct = default)
            => throw new OperationCanceledException();
    }
}

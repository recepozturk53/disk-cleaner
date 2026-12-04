using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Plan §5: "araç yok" ile "ölçemedim" ayrılır; kilit riski silmeyi denemeden önce
/// kullanıcıya söylenir ve süreç <b>öldürülmez</b>.
/// </summary>
public sealed class ToolPresenceDetectorTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task MissingPathIsNotInstalled()
    {
        var detector = new ToolPresenceDetector("GenericCache");

        var result = await detector.DetectAsync(Target(_temp.Combine("yok")));

        Assert.Equal(DetectionStatus.NotInstalled, result.Status);
        Assert.False(result.IsActionable);

        // "Yok" güvenilir cevaptır: UI "ölçülemedi" değil "bulunamadı" göstermeli.
        Assert.True(result.IsMeasurementReliable);
    }

    [Fact]
    public async Task ExistingPathIsActionable()
    {
        var cache = _temp.CreateDirectory("cache");

        var result = await new ToolPresenceDetector("GenericCache").DetectAsync(Target(cache));

        Assert.True(result.IsActionable);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task RunningBlockingProcessIsReportedWithoutBlockingTheTarget()
    {
        // ★ Oturumda `uv cache clean` 300 sn bekleyip timeout'a düştü; sebebi bir MCP
        // sunucusu çalıştıran uvx süreciydi. Kullanıcı bunu önceden görmeli.
        var cache = _temp.CreateDirectory("cache");

        var detector = new ToolPresenceDetector(
            "PythonToolchain",
            findProcesses: name => name == "uvx" ? [4242] : []);

        var result = await detector.DetectAsync(Target(cache) with
        {
            BlockingProcesses = ["uv", "uvx"]
        });

        // Uyarı, engel değil: kullanıcı yine de seçebilir.
        Assert.True(result.IsActionable);
        Assert.Contains("uvx", result.Note);
        Assert.Contains("4242", result.Note);

        // ★ Uygulama süreç kapatmaz; metin bunu açıkça söylemeli (plan §8).
        Assert.Contains("süreç kapatmaz", result.Note);
    }

    [Fact]
    public async Task ProcessListFailureDoesNotBlockTheTarget()
    {
        var cache = _temp.CreateDirectory("cache");

        var detector = new ToolPresenceDetector(
            "PythonToolchain",
            findProcesses: _ => []);

        var result = await detector.DetectAsync(Target(cache) with
        {
            BlockingProcesses = ["uv"]
        });

        // Gerçek kilit kontrolü yürütmeden hemen önce (PreflightChecks) yapılır.
        Assert.True(result.IsActionable);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task ToolCommandWithoutAPathIsNotCalledMissing()
    {
        // Ölçülecek yolu olmayan araç komutu hedefi: varlığı doğrulanamaz ama
        // komut hedefin kendi işi, engellenmez.
        var detector = new ToolPresenceDetector("NodeToolchain");

        var result = await detector.DetectAsync(Target(_temp.Root) with
        {
            Method = new CleanupMethod.ToolCommand("npm", "cache clean --force", null, null)
        });

        Assert.True(result.IsActionable);
    }

    private static CleanupTarget Target(string path) => new()
    {
        Id = "test.cache",
        DisplayName = "Test önbelleği",
        Category = "Test",
        Risk = RiskLevel.Safe,
        SafetyRationale = "test",
        Consequence = "test",
        Method = new CleanupMethod.ClearDirectoryContents(path)
    };
}

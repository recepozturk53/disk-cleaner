using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Plan §5 ve kabul kriteri 5: Docker kapalıyken "0 GB" değil "ölçülemedi"
/// gösterilir; volume'ler asla toplu silinmez.
/// </summary>
public sealed class DockerDetectorTests
{
    [Fact]
    public async Task StoppedDaemonIsUnmeasurableNotEmpty()
    {
        // ★ Oturumda olan: Docker kapalıyken `docker system df` 0 döndürdü ve her
        // şey "temiz" göründü. Komut başarılı (çıkış 0) ama sunucu sürümü boş.
        var runner = new FakeCommandRunner().WhenOk("info", string.Empty);

        var result = await new DockerDetector(runner).DetectAsync(VolumeTarget());

        Assert.Equal(DetectionStatus.Unavailable, result.Status);
        Assert.False(result.IsActionable);
        Assert.False(result.IsMeasurementReliable);
        Assert.Contains("Docker Desktop", result.Note);
    }

    [Fact]
    public async Task DaemonStateIsCheckedBeforeAnythingElse()
    {
        var runner = new FakeCommandRunner().WhenOk("info", string.Empty);

        await new DockerDetector(runner).DetectAsync(VolumeTarget());

        // Volume listesi hiç sorulmaz: daemon kapalıyken cevabı yanıltıcı olurdu.
        Assert.Equal(["docker info --format {{.ServerVersion}}"], runner.Invocations);
    }

    [Fact]
    public async Task MissingDockerIsNotInstalledNotUnmeasurable()
    {
        // Süreç hiç başlatılamadı (çıkış kodu -1): araç kurulu değil.
        var runner = new FakeCommandRunner
        {
            Default = new CommandResult(false, -1, "'docker' çalıştırılamadı")
        };

        var result = await new DockerDetector(runner).DetectAsync(VolumeTarget());

        Assert.Equal(DetectionStatus.NotInstalled, result.Status);

        // "Yok" güvenilir bir cevap: hedef gerçekten burada değil.
        Assert.True(result.IsMeasurementReliable);
    }

    [Fact]
    public async Task DanglingVolumesAreListedOneByOne()
    {
        var runner = new FakeCommandRunner()
            .WhenOk("info", "27.3.1")
            .WhenOk("volume ls", "blackcave_postgres_data\ncosmos-bot_postgres_data\nvfs_db_data")
            .WhenOk("system df", """
                {"Volumes":[
                  {"Name":"blackcave_postgres_data","Size":"1.5GB"},
                  {"Name":"cosmos-bot_postgres_data","Size":"320MB"}
                ]}
                """);

        var result = await new DockerDetector(runner).DetectAsync(VolumeTarget());

        // ★ Oturumun dersi: bu adlar gerçek veritabanı verisiydi. Üçü de ayrı ayrı
        // listelenir, hiçbiri varsayılan onaylı gelmez.
        Assert.Equal(3, result.Items.Count);
        Assert.Contains("blackcave_postgres_data", result.Items.Select(item => item.Id));

        var measured = result.Items.Single(item => item.Id == "blackcave_postgres_data");

        Assert.Equal(1_500_000_000, measured.AllocatedBytes);

        // Boyutu bilinmeyen volume "0 B" değil "bilinmiyor".
        var unknown = result.Items.Single(item => item.Id == "vfs_db_data");

        Assert.False(unknown.IsSizeKnown);
    }

    [Fact]
    public async Task PruneIsNeverCalledForVolumes()
    {
        var runner = new FakeCommandRunner()
            .WhenOk("info", "27.3.1")
            .WhenOk("volume ls", "data_one\ndata_two")
            .WhenOk("system df", "{}");

        await new DockerDetector(runner).DetectAsync(VolumeTarget());

        // ★ Plan §5: `docker volume prune` bu kategoride hiç kullanılmaz.
        Assert.All(runner.Invocations, invocation => Assert.DoesNotContain(
            "prune",
            invocation,
            StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task UnreadableVolumeListBlocksDeletion()
    {
        var runner = new FakeCommandRunner()
            .WhenOk("info", "27.3.1")
            .When("volume ls", new CommandResult(false, 1, "permission denied"));

        var result = await new DockerDetector(runner).DetectAsync(VolumeTarget());

        Assert.False(result.IsActionable);
        Assert.Contains("permission denied", result.Note);
    }

    [Fact]
    public async Task UnmeasurableVolumeSizesDoNotBlockListing()
    {
        // `system df -v` yavaş veya başarısız olabilir; boyut bilinmemesi volume'ün
        // listelenmesini engellemez, yalnızca boyutu "bilinmiyor" kalır.
        var runner = new FakeCommandRunner()
            .WhenOk("info", "27.3.1")
            .WhenOk("volume ls", "data_one")
            .When("system df", new CommandResult(false, 1, "timeout"));

        var result = await new DockerDetector(runner).DetectAsync(VolumeTarget());

        var item = Assert.Single(result.Items);

        Assert.False(item.IsSizeKnown);
        Assert.True(result.IsActionable);
    }

    [Fact]
    public async Task NonVolumeTargetsOnlyNeedARunningDaemon()
    {
        var runner = new FakeCommandRunner().WhenOk("info", "27.3.1");

        var result = await new DockerDetector(runner).DetectAsync(VolumeTarget() with
        {
            Id = "docker.builder-cache",
            ItemizedConsent = false,
            Method = new CleanupMethod.ToolCommand("docker", "builder prune -af", null, null)
        });

        Assert.True(result.IsActionable);
        Assert.Empty(result.Items);
    }

    [Theory]
    [InlineData("1.5GB", 1_500_000_000L)]
    [InlineData("320MB", 320_000_000L)]
    [InlineData("512kB", 512_000L)]
    [InlineData("0B", 0L)]
    [InlineData("1GiB", 1_073_741_824L)]
    public void DockerSizesAreParsedWithSiUnits(string text, long expected)
    {
        // Docker SI önekleri kullanır (kB = 1000); ikilik varsayılırsa raporlanan
        // kazanç %7 şişer.
        Assert.Equal(expected, DockerDetector.ParseDockerSize(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("N/A")]
    [InlineData("bilinmiyor")]
    [InlineData("12XB")]
    public void UnparsableSizesAreUnknownNotZero(string text)
    {
        // ★ "0 B" ile "ölçemedim" karışmaz.
        Assert.Null(DockerDetector.ParseDockerSize(text));
    }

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

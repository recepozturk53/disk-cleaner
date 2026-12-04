using System.IO.Pipes;
using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Execution;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Elevation;

/// <summary>
/// Kanal üzerinden uçtan uca devretme testleri (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// ★ Gerçek adlandırılmış kanal kullanılır, ama <b>gerçek yükseltme yoktur</b>:
/// "yardımcı süreç" testin içinde çalışan bir görevdir. Böylece protokolün iki ucu da
/// doğrulanır, UAC istemi açılmaz ve hiçbir sistem yolu silinmez (plan §10).
/// </para>
/// <para>
/// Windows dışında adlandırılmış kanal semantiği farklı olduğu için bu testler
/// yalnızca Windows'ta anlamlıdır; <see cref="WindowsOnlyFactAttribute" /> ile atlanır.
/// </para>
/// </remarks>
public sealed class NamedPipeElevationBrokerTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    [WindowsOnlyFact]
    public async Task Istek_kanaldan_gider_yanit_kanaldan_doner()
    {
        var path = _temp.CreateDirectory("win-temp");
        _temp.CreateFile(Path.Combine("win-temp", "a.bin"), 4096);

        var launcher = new InProcessLauncher(name => ServeAsync(name, ElevatedTarget("windows.temp", path)));
        var broker = new NamedPipeElevationBroker(
            launcher,
            rulesPath: null,
            connectTimeout: TimeSpan.FromSeconds(20),
            workTimeout: TimeSpan.FromSeconds(30));

        var response = await broker.RunElevatedAsync(Selection(ElevatedTarget("windows.temp", path)));

        Assert.Equal(ElevationStatus.Completed, response.Status);

        var result = Assert.Single(response.Results);

        Assert.Equal("windows.temp", result.TargetId);
        Assert.True(result.FreedBytes >= 4096);

        // Kanal adı komut satırından geçer; hedef listesi geçmez (plan §9).
        Assert.True(ElevationPipe.IsValidName(launcher.LastPipeName));
    }

    [WindowsOnlyFact]
    public async Task Her_cagri_yeni_kanal_adi_kullanir()
    {
        var path = _temp.CreateDirectory("win-temp");
        var target = ElevatedTarget("windows.temp", path);

        var names = new List<string>();

        var launcher = new InProcessLauncher(name =>
        {
            names.Add(name);

            return ServeAsync(name, target);
        });

        var broker = new NamedPipeElevationBroker(launcher, null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30));

        await broker.RunElevatedAsync(Selection(target));
        await broker.RunElevatedAsync(Selection(target));

        // ★ Ad her çağrıda yenilenir: başka bir süreç adı öğrenip sonraki isteği
        // çalamaz.
        Assert.Equal(2, names.Count);
        Assert.NotEqual(names[0], names[1]);
    }

    [Fact]
    public async Task Surec_baslatilamazsa_sonuc_bilinmiyor_olarak_doner()
    {
        var target = ElevatedTarget("windows.temp", _temp.CreateDirectory("win-temp"));

        var broker = new NamedPipeElevationBroker(
            new FailingLauncher(ElevationStatus.Failed, "başlatılamadı"),
            null,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(2));

        var response = await broker.RunElevatedAsync(Selection(target));

        Assert.Equal(ElevationStatus.Failed, response.Status);
        Assert.Empty(response.Results);
    }

    [Fact]
    public async Task UAC_reddi_ayri_durum_olarak_doner()
    {
        var target = ElevatedTarget("windows.temp", _temp.CreateDirectory("win-temp"));

        var broker = new NamedPipeElevationBroker(
            new FailingLauncher(ElevationStatus.DeclinedByUser, "yönetici izni verilmedi"),
            null,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(2));

        var response = await broker.RunElevatedAsync(Selection(target));

        // Kullanıcının kararı bir hata değil: ayrı durum, ayrı mesaj.
        Assert.Equal(ElevationStatus.DeclinedByUser, response.Status);
        Assert.Contains("izni verilmedi", response.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [WindowsOnlyFact]
    public async Task Yardimci_baglanmazsa_zaman_asimi_ile_biter()
    {
        var target = ElevatedTarget("windows.temp", _temp.CreateDirectory("win-temp"));

        // Süreç "başladı" der ama kanala hiç bağlanmaz: ana uygulama sonsuza
        // kadar beklememeli.
        var broker = new NamedPipeElevationBroker(
            new SilentLauncher(),
            null,
            connectTimeout: TimeSpan.FromMilliseconds(400),
            workTimeout: TimeSpan.FromSeconds(2));

        var response = await broker.RunElevatedAsync(Selection(target));

        Assert.Equal(ElevationStatus.Failed, response.Status);
        Assert.Contains("zaman aşımı", response.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Yukseltme_gerektiren_hedef_yoksa_istem_acilmaz()
    {
        var normal = ElevatedTarget("npm.cache", _temp.CreateDirectory("npm")) with
        {
            RequiresElevation = false
        };

        var launcher = new SilentLauncher();
        var broker = new NamedPipeElevationBroker(launcher, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

        var response = await broker.RunElevatedAsync(Selection(normal));

        Assert.Equal(ElevationStatus.Rejected, response.Status);
        Assert.Equal(0, launcher.LaunchCount);
    }

    /// <summary>
    /// Yükseltilmiş sürecin yaptığı işi testin içinde yapar: kanala istemci olarak
    /// bağlanır, isteği okur, <see cref="ElevationRequestHandler" /> ile çalıştırır,
    /// yanıtı yazar.
    /// </summary>
    private async Task ServeAsync(string pipeName, CleanupTarget target)
    {
        using var client = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        await client.ConnectAsync(timeout: 20_000);

        var requestJson = await ElevationPipe.ReadMessageAsync(client);

        var handler = new ElevationRequestHandler(
            new RuleSet([target], []),
            _ =>
            {
                var guard = new PathGuard(new RuleScope([_temp.Root]));

                return new CleanupRunner(
                    new FileSystemExecutor(guard, new Win32DiskUsageReader()),
                    new CommandExecutor(),
                    new PreflightChecks(guard, FakeLockDetector.None),
                    new ExecutionJournal(_temp.Combine("elevated-journal.jsonl")),
                    new FakeFreeSpaceReader(null, null),
                    elevation: null,
                    // "Yardımcı süreç" rolündeyiz: iş burada yapılır.
                    isElevated: () => true);
            });

        var response = await handler.HandleAsync(requestJson);

        await ElevationPipe.WriteMessageAsync(client, response.ToJson());
    }

    private static CleanupSelection Selection(CleanupTarget target)
        => new([new ScannedTarget(target, 0, 0, 0, null, ScanStatus.Ok, 0, 0)]);

    private static CleanupTarget ElevatedTarget(string id, string path) => new()
    {
        Id = id,
        DisplayName = id,
        Category = "Yönetici Hedefleri",
        Risk = RiskLevel.Safe,
        SafetyRationale = "test gerekçesi",
        Consequence = "test sonucu. Yönetici izni istenir.",
        Method = new CleanupMethod.ClearDirectoryContents(path),
        RequiresElevation = true
    };

    public void Dispose() => _temp.Dispose();

    /// <summary>Yardımcı süreç yerine testin içinde bir görev başlatan başlatıcı.</summary>
    private sealed class InProcessLauncher : IElevatedProcessLauncher
    {
        private readonly Func<string, Task> _serve;

        public InProcessLauncher(Func<string, Task> serve) => _serve = serve;

        public string? LastPipeName { get; private set; }

        public bool IsAvailable => true;

        public ElevatedLaunch Launch(string pipeName)
        {
            LastPipeName = pipeName;

            var work = Task.Run(() => _serve(pipeName));

            return new ElevatedLaunch(ElevationStatus.Completed, null, async ct =>
            {
                await work.WaitAsync(ct);

                return 0;
            });
        }
    }

    /// <summary>Hiç başlatılamayan yardımcı süreç.</summary>
    private sealed class FailingLauncher : IElevatedProcessLauncher
    {
        private readonly ElevationStatus _status;
        private readonly string _message;

        public FailingLauncher(ElevationStatus status, string message)
        {
            _status = status;
            _message = message;
        }

        public bool IsAvailable => true;

        public ElevatedLaunch Launch(string pipeName) => ElevatedLaunch.Failure(_status, _message);
    }

    /// <summary>Başladığını söyleyip kanala hiç bağlanmayan yardımcı süreç.</summary>
    private sealed class SilentLauncher : IElevatedProcessLauncher
    {
        public int LaunchCount { get; private set; }

        public bool IsAvailable => true;

        public ElevatedLaunch Launch(string pipeName)
        {
            LaunchCount++;

            return new ElevatedLaunch(
                ElevationStatus.Completed,
                null,
                _ => Task.FromResult(0));
        }
    }
}

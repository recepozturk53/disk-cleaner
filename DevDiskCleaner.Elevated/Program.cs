using System.IO.Pipes;
using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Elevated;

/// <summary>
/// Yükseltilmiş yardımcı süreç (plan §9): yalnızca yönetici gerektiren hedefleri
/// çalıştırır ve kapanır.
/// </summary>
/// <remarks>
/// <para>
/// ★ Bu sürecin tamamı yönetici yetkisiyle koşar, bu yüzden kasten <b>küçük</b>:
/// UI yok, tarama yok, sürücü keşfi yok, kullanıcı etkileşimi yok. Yaptığı tek iş
/// kanaldan bir istek okumak, doğrulamak, çalıştırmak ve yanıtı yazmaktır.
/// </para>
/// <para>
/// ★ Komut satırından <b>yalnızca kanal adı</b> alır. Hedef listesi, onay metni ve
/// kilit politikası kanaldan gelir; böylece komut satırına argüman sokarak
/// yükseltilmiş silme tetiklenemez.
/// </para>
/// </remarks>
internal static class Program
{
    /// <summary>İş başarıyla yapıldı (ya da bilinçli olarak reddedildi).</summary>
    private const int ExitOk = 0;

    /// <summary>Kullanım hatası: kanal adı eksik veya biçimsiz.</summary>
    private const int ExitUsage = 2;

    /// <summary>Kanal kurulamadı veya iş yapılamadı.</summary>
    private const int ExitFailed = 3;

    /// <summary>
    /// Yardımcı sürecin girişi.
    /// </summary>
    /// <param name="args">Yalnızca <c>--pipe &lt;ad&gt;</c> kabul edilir.</param>
    private static async Task<int> Main(string[] args)
    {
        var pipeName = ReadPipeName(args);

        if (pipeName is null)
        {
            // Kullanıcı bu süreci elle çalıştırmış olabilir: ne yaptığını söyle,
            // hiçbir şey silme.
            await Console.Error.WriteLineAsync(
                "DevDiskCleaner yardımcı süreci. Elle çalıştırılmaz; "
                + "DevDiskCleaner uygulaması tarafından başlatılır.").ConfigureAwait(false);

            return ExitUsage;
        }

        using var cancellation = new CancellationTokenSource();

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        try
        {
            return await RunAsync(pipeName, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ExitFailed;
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or TimeoutException)
        {
            await Console.Error.WriteLineAsync("Kanal hatası: " + exception.Message)
                .ConfigureAwait(false);

            return ExitFailed;
        }
    }

    private static async Task<int> RunAsync(string pipeName, CancellationToken ct)
    {
        using var client = new NamedPipeClientStream(
            serverName: ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        // Ana süreç kanalı bizden önce açar; bağlanamıyorsak iş yok.
        await client.ConnectAsync(timeout: 30_000, ct).ConfigureAwait(false);

        var requestJson = await ElevationPipe.ReadMessageAsync(client, ct).ConfigureAwait(false);

        // ★ Kurallar BURADA yüklenir: gömülü kaynak + bu sürecin kendi hesapladığı
        // standart kullanıcı yolu. İstekteki rulesPath kural yüklemek için
        // kullanılmaz (bkz. ElevationRequest.RulesPath).
        var ruleSet = await RuleLoader.CreateDefault().LoadAsync(ct).ConfigureAwait(false);

        var journal = ExecutionJournal.CreateDefault();

        var handler = new ElevationRequestHandler(
            ruleSet,
            targets => CreateRunner(targets, journal));

        var response = await handler.HandleAsync(requestJson, ct).ConfigureAwait(false);

        await ElevationPipe.WriteMessageAsync(client, response.ToJson(), ct).ConfigureAwait(false);

        return response.Status is ElevationStatus.Completed or ElevationStatus.Rejected
            ? ExitOk
            : ExitFailed;
    }

    /// <summary>
    /// Yürütücüyü kurar. ★ Guard kapsamı <b>yalnızca istenen hedeflerin yolları</b>
    /// ile sınırlıdır: yükseltilmiş süreç bile kural kapsamı dışına çıkamaz.
    /// </summary>
    private static CleanupRunner CreateRunner(
        IReadOnlyList<CleanupTarget> targets,
        ExecutionJournal journal)
    {
        var guard = new PathGuard(new RuleScope(targets
            .SelectMany(target => target.Method.AffectedPaths)
            .Where(path => !string.IsNullOrWhiteSpace(path))));

        return new CleanupRunner(
            new FileSystemExecutor(guard, new Win32DiskUsageReader()),
            new CommandExecutor(),
            new PreflightChecks(guard, new RestartManagerLockDetector()),
            journal,
            new DriveFreeSpaceReader(),
            // Zaten yükseltilmişiz: ikinci bir süreç başlatılmaz, iş burada yapılır.
            elevation: null,
            isElevated: () => true);
    }

    /// <summary>
    /// Komut satırından kanal adını okur. Beklenmeyen argüman veya biçimsiz ad
    /// <c>null</c> döndürür — tahmin etmeye çalışmaz.
    /// </summary>
    private static string? ReadPipeName(string[] args)
    {
        if (args.Length != 2
            || !string.Equals(args[0], "--pipe", StringComparison.Ordinal)
            || !ElevationPipe.IsValidName(args[1]))
        {
            return null;
        }

        return args[1];
    }
}

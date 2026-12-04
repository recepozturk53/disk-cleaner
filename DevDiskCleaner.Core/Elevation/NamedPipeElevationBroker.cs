using System.IO.Pipes;
using DevDiskCleaner.Core.Planning;

namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yükseltme gereken hedefleri adlandırılmış kanal üzerinden yardımcı sürece
/// devreden uygulama (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// Akış: ana süreç kanal <b>sunucusunu</b> açar → yardımcı süreci yükseltilmiş
/// başlatır → yardımcı istemci olarak bağlanır → ana süreç isteği yazar → yardımcı
/// işi yapıp yanıtı yazar → kanal kapanır → yardımcı süreç biter.
/// </para>
/// <para>
/// ★ Sunucunun ana (yükseltilmemiş) tarafta olması bilinçli: kanalı <b>biz</b>
/// yaratırız, adını biz üretiriz ve yardımcı yalnızca bize bağlanır. Tersi olsaydı
/// yükseltilmiş süreç keyfi bir istemciden iş kabul edebilirdi.
/// </para>
/// <para>
/// ★ Kanal tek örneklidir (<c>maxNumberOfServerInstances: 1</c>) ve ad her çağrıda
/// yeniden üretilir: başka bir süreç aynı adla ikinci bir sunucu açıp isteği
/// çalamaz.
/// </para>
/// <para>
/// Her adımda zaman aşımı var. Yardımcı süreç hiç bağlanmazsa (kullanıcı istemi
/// bekletir, sonra kapatır) ana uygulama sonsuza kadar beklemez.
/// </para>
/// </remarks>
public sealed class NamedPipeElevationBroker : IElevationBroker
{
    private readonly IElevatedProcessLauncher _launcher;
    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _workTimeout;
    private readonly string? _rulesPath;

    /// <param name="launcher">Yardımcı süreci başlatan bileşen.</param>
    /// <param name="rulesPath">
    /// Kullanıcı kural dosyasının yolu; yardımcı süreç aynı kuralları yüklesin diye
    /// iletilir. <c>null</c> ise yalnızca gömülü kurallar kullanılır.
    /// </param>
    /// <param name="connectTimeout">
    /// Yardımcının bağlanması için beklenecek süre. Varsayılan 2 dakika: UAC istemi
    /// kullanıcıyı bekler, bu yüzden cömert.
    /// </param>
    /// <param name="workTimeout">
    /// Yanıtın gelmesi için beklenecek süre. Varsayılan 30 dakika:
    /// <c>C:\Windows\Temp</c> büyük olabilir.
    /// </param>
    public NamedPipeElevationBroker(
        IElevatedProcessLauncher launcher,
        string? rulesPath = null,
        TimeSpan? connectTimeout = null,
        TimeSpan? workTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(launcher);

        _launcher = launcher;
        _rulesPath = rulesPath;
        _connectTimeout = connectTimeout ?? TimeSpan.FromMinutes(2);
        _workTimeout = workTimeout ?? TimeSpan.FromMinutes(30);
    }

    /// <inheritdoc />
    public bool IsAvailable => _launcher.IsAvailable;

    /// <inheritdoc />
    public async Task<ElevationResponse> RunElevatedAsync(
        CleanupSelection selection,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selection);

        var targetIds = selection.ElevationRequired
            .Select(scanned => scanned.Target.Id)
            .Where(ElevationRequest.IsAcceptableId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (targetIds.Length == 0)
        {
            return ElevationResponse.Reject("Yönetici yetkisi gerektiren seçili hedef yok.");
        }

        if (!_launcher.IsAvailable)
        {
            return new ElevationResponse
            {
                Status = ElevationStatus.Unavailable,
                Message = "Yükseltilmiş yardımcı süreç bu makinede kullanılamıyor."
            };
        }

        var pipeName = ElevationPipe.CreateName();

        var request = new ElevationRequest
        {
            TargetIds = targetIds,
            TypedConfirmation = selection.TypedConfirmation,
            LockPolicy = selection.LockPolicy,
            RulesPath = _rulesPath
        };

        try
        {
            return await ExchangeAsync(pipeName, request, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new ElevationResponse
            {
                Status = ElevationStatus.Cancelled,
                Message = "Yükseltilmiş yürütme iptal edildi. Tamamlanan hedefler geri alınmaz."
            };
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or TimeoutException
                                              or OperationCanceledException)
        {
            // ★ "Kanal kurulamadı" ile "0 bayt kazanıldı" karıştırılmaz: sonuç
            // bilinmiyor ve kullanıcıya öyle söylenir.
            return new ElevationResponse
            {
                Status = ElevationStatus.Failed,
                Message = "Yükseltilmiş süreçle iletişim kurulamadı: " + exception.Message
            };
        }
    }

    private async Task<ElevationResponse> ExchangeAsync(
        string pipeName,
        ElevationRequest request,
        CancellationToken ct)
    {
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        // Süreç başlatmadan sunucu hazır olmalı: yardımcı anında bağlanabilir.
        var launch = _launcher.Launch(pipeName);

        if (!launch.Started)
        {
            return new ElevationResponse
            {
                Status = launch.Status,
                Message = launch.Message
            };
        }

        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(_connectTimeout);

        try
        {
            await server.WaitForConnectionAsync(connectCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ElevationResponse
            {
                Status = ElevationStatus.Failed,
                Message = "Yükseltilmiş süreç kanala bağlanmadı (zaman aşımı). Hiçbir şey silinmedi."
            };
        }

        using var workCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        workCts.CancelAfter(_workTimeout);

        await ElevationPipe.WriteMessageAsync(server, request.ToJson(), workCts.Token)
            .ConfigureAwait(false);

        string? responseJson;

        try
        {
            responseJson = await ElevationPipe.ReadMessageAsync(server, workCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ElevationResponse
            {
                Status = ElevationStatus.Failed,
                Message = "Yükseltilmiş süreç yanıt vermedi (zaman aşımı). "
                    + "Bazı hedefler silinmiş olabilir; günlüğe bakın."
            };
        }

        var response = ElevationResponse.TryParse(responseJson);

        if (response is null)
        {
            // ★ Yanıt okunamadıysa iş yapılmış olabilir. "Hiçbir şey olmadı" demiyoruz.
            return new ElevationResponse
            {
                Status = ElevationStatus.Failed,
                Message = "Yükseltilmiş sürecin yanıtı anlaşılamadı. "
                    + "Ne silindiğini görmek için günlüğe bakın."
            };
        }

        return response;
    }
}

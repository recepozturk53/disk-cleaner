using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yükseltilmiş süreçte isteği doğrulayıp çalıştıran bileşen (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// ★ Bu sınıf <b>yükseltilmiş</b> bağlamda çalışır; buradaki her doğrulama son
/// savunma hattıdır. Çağıran taraf aynı kontrolleri yapmış olsa bile hepsi burada
/// yeniden yapılır: yükseltilmiş süreç çağırana güvenmez.
/// </para>
/// <para>
/// Reddedilen her durum: tanınmayan sözleşme sürümü, kural kümesinde olmayan hedef
/// id'si, <see cref="CleanupTarget.RequiresElevation" /> olmayan hedef (yönetici
/// gerekmeyen işi yönetici olarak yapmayız), hassas hedefte eksik yazılı onay.
/// </para>
/// <para>
/// UI, tarama ve kural birleştirme buraya girmez: yükseltilmiş kod yüzeyi küçük kalır.
/// Hedefin boyutu da ölçülmez — yükseltilmiş süreç ölçmek için değil silmek için var.
/// </para>
/// </remarks>
public sealed class ElevationRequestHandler
{
    private readonly RuleSet _rules;
    private readonly Func<IReadOnlyList<CleanupTarget>, ICleanupExecutor> _executorFactory;

    /// <param name="rules">
    /// Yükseltilmiş sürecin kendi yüklediği kural kümesi. Hedef yolları buradan
    /// çözülür; istekte yol gelmez.
    /// </param>
    /// <param name="executorFactory">
    /// Hedef listesinden yürütücü üretir. Yürütücü, kapsamı yalnızca bu hedeflerin
    /// yollarıyla sınırlı bir <see cref="Safety.PathGuard" /> taşımalıdır.
    /// </param>
    public ElevationRequestHandler(
        RuleSet rules,
        Func<IReadOnlyList<CleanupTarget>, ICleanupExecutor> executorFactory)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(executorFactory);

        _rules = rules;
        _executorFactory = executorFactory;
    }

    /// <summary>
    /// İsteği doğrular ve kabul ederse çalıştırır. Hiçbir koşulda istisna
    /// fırlatmaz: hata da bir yanıttır.
    /// </summary>
    /// <param name="requestJson">Kanaldan okunan ham satır.</param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<ElevationResponse> HandleAsync(string? requestJson, CancellationToken ct = default)
    {
        var request = ElevationRequest.TryParse(requestJson);

        if (request is null)
        {
            return ElevationResponse.Reject(
                "İstek okunamadı: biçim bozuk, sözleşme sürümü tanınmıyor veya hedef id'si kabul edilemez.");
        }

        var resolved = new List<CleanupTarget>();
        var unknown = new List<string>();
        var notElevated = new List<string>();

        foreach (var id in request.TargetIds)
        {
            var target = _rules.Targets.FirstOrDefault(
                candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));

            if (target is null)
            {
                unknown.Add(id);
                continue;
            }

            if (!target.RequiresElevation)
            {
                // Yönetici gerekmeyen hedef yükseltilmiş süreçte çalıştırılmaz:
                // yükseltilmiş yetkiyle yapılan iş en aza indirilir.
                notElevated.Add(id);
                continue;
            }

            resolved.Add(target);
        }

        if (unknown.Count > 0)
        {
            return ElevationResponse.Reject(
                "Kural kümesinde olmayan hedef istendi: " + string.Join(", ", unknown));
        }

        if (notElevated.Count > 0)
        {
            return ElevationResponse.Reject(
                "Yönetici yetkisi gerektirmeyen hedef yükseltilmiş süreçte çalıştırılmaz: "
                + string.Join(", ", notElevated));
        }

        if (resolved.Count == 0)
        {
            return ElevationResponse.Reject("İstekte çalıştırılacak hedef yok.");
        }

        var selection = BuildSelection(resolved, request);

        if (!selection.IsApproved)
        {
            // ★ Yazılı onay yükseltilmiş tarafta ikinci kez doğrulanır.
            return ElevationResponse.Reject(
                selection.RejectionReason ?? "Seçim onaylanmadı.");
        }

        try
        {
            var executor = _executorFactory(resolved);
            var report = await executor.ExecuteAsync(selection, progress: null, ct).ConfigureAwait(false);

            return ElevationResponse.FromReport(report);
        }
        catch (OperationCanceledException)
        {
            return new ElevationResponse
            {
                Status = ElevationStatus.Cancelled,
                Message = "Yükseltilmiş yürütme iptal edildi."
            };
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or NotSupportedException
                                              or System.Security.SecurityException)
        {
            return new ElevationResponse
            {
                Status = ElevationStatus.Failed,
                Message = "Yükseltilmiş yürütme başarısız: " + exception.Message
            };
        }
    }

    private static CleanupSelection BuildSelection(
        IReadOnlyList<CleanupTarget> targets,
        ElevationRequest request)
    {
        // Yükseltilmiş süreç ölçüm yapmaz: boyut alanları 0, durum Ok. Kazanç
        // yürütme sırasında gerçekten silinenden hesaplanır, tahminden değil.
        var scanned = targets.Select(target => new ScannedTarget(
            target,
            LogicalBytes: 0,
            AllocatedBytes: 0,
            FileCount: 0,
            LastWriteUtc: null,
            Status: ScanStatus.Ok,
            DeniedPathCount: 0,
            SkippedReparsePointCount: 0));

        return new CleanupSelection(scanned, request.TypedConfirmation, request.LockPolicy);
    }
}

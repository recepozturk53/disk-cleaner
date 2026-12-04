using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>
/// Testlerde yükseltme devretmesinin yerine geçer. Gerçek broker UAC istemi açar ve
/// <c>C:\Windows\Temp</c>'e dokunur; ikisi de testte yapılamaz (plan §10).
/// </summary>
internal sealed class FakeElevationBroker : IElevationBroker
{
    private readonly Func<CleanupSelection, ElevationResponse> _responder;

    private FakeElevationBroker(bool available, Func<CleanupSelection, ElevationResponse> responder)
    {
        IsAvailable = available;
        _responder = responder;
    }

    /// <inheritdoc />
    public bool IsAvailable { get; }

    /// <summary>Kaç kez çağrıldı: hedef başına değil, bir kez çağrılması beklenir.</summary>
    public int CallCount { get; private set; }

    /// <summary>Son istekte gönderilen hedef id'leri.</summary>
    public IReadOnlyList<string> LastRequestedIds { get; private set; } = [];

    /// <summary>İstenen hedefleri başarıyla yapmış gibi davranan broker.</summary>
    /// <param name="freed">Hedef id'si ve kazanılan bayt çiftleri.</param>
    public static FakeElevationBroker Completing(params (string Id, long Bytes)[] freed)
        => new(available: true, _ => new ElevationResponse
        {
            Status = ElevationStatus.Completed,
            Results =
            [
                .. freed.Select(item => new ElevatedTargetResult
                {
                    TargetId = item.Id,
                    DisplayName = item.Id,
                    Outcome = CleanupOutcome.Succeeded,
                    FreedBytes = item.Bytes,
                    DeletedFileCount = 1
                })
            ]
        });

    /// <summary>Kullanıcının UAC istemini reddettiği durum.</summary>
    public static FakeElevationBroker Declining()
        => new(available: true, _ => new ElevationResponse
        {
            Status = ElevationStatus.DeclinedByUser,
            Message = "yönetici izni verilmedi; hedef atlandı"
        });

    /// <summary>Yardımcı sürecin bu makinede bulunmadığı durum.</summary>
    public static FakeElevationBroker Unavailable()
        => new(available: false, _ => new ElevationResponse
        {
            Status = ElevationStatus.Unavailable,
            Message = "yükseltme kullanılamıyor"
        });

    /// <inheritdoc />
    public Task<ElevationResponse> RunElevatedAsync(
        CleanupSelection selection,
        CancellationToken ct = default)
    {
        CallCount++;
        LastRequestedIds = [.. selection.ElevationRequired.Select(scanned => scanned.Target.Id)];

        return Task.FromResult(_responder(selection));
    }
}

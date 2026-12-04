namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yükseltilmiş yardımcı süreci başlatan bileşen (plan §9).
/// </summary>
/// <remarks>
/// Ayrı arayüz olmasının sebebi plan §10: testler UAC istemi açmadan
/// "kullanıcı reddetti" ve "süreç başlatılamadı" yollarını doğrulayabilmeli.
/// </remarks>
public interface IElevatedProcessLauncher
{
    /// <summary>
    /// Yardımcı sürecin çalıştırılabilir dosyası bu makinede bulunuyor mu.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Yardımcı süreci yükseltilmiş olarak başlatır ve kanal adını ona verir.
    /// </summary>
    /// <param name="pipeName">
    /// Bağlanılacak kanalın adı. ★ Komut satırından <b>yalnızca bu</b> geçer; hedef
    /// listesi kanaldan gider (plan §9, komut satırı enjeksiyonu).
    /// </param>
    /// <returns>
    /// Başlatılan süreç tutamacı, ya da başlatılamadıysa sebebiyle birlikte
    /// başarısızlık. İstisna fırlatmaz.
    /// </returns>
    ElevatedLaunch Launch(string pipeName);
}

/// <summary>Yükseltilmiş süreç başlatma denemesinin sonucu.</summary>
/// <param name="Status">
/// <see cref="ElevationStatus.Completed" /> burada "süreç başladı" demektir;
/// işin sonucu kanaldan gelir.
/// </param>
/// <param name="Message">Başarısızlığın Türkçe sebebi.</param>
/// <param name="WaitForExitAsync">
/// Sürecin bitmesini bekleyen çağrı; başlatılamadıysa <c>null</c>.
/// </param>
public sealed record ElevatedLaunch(
    ElevationStatus Status,
    string? Message,
    Func<CancellationToken, Task<int>>? WaitForExitAsync)
{
    /// <summary>Süreç başladı mı.</summary>
    public bool Started => WaitForExitAsync is not null;

    /// <summary>Başlatılamadı: sebebiyle birlikte.</summary>
    /// <param name="status">Başarısızlık türü.</param>
    /// <param name="message">Türkçe gerekçe.</param>
    public static ElevatedLaunch Failure(ElevationStatus status, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        return new ElevatedLaunch(status, message, null);
    }
}

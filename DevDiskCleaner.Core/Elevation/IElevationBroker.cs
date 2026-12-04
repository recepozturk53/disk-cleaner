using DevDiskCleaner.Core.Planning;

namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yönetici yetkisi gerektiren hedefleri ayrı, yükseltilmiş bir sürece devreden
/// bileşen (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// Uygulama normal kullanıcı olarak başlar ve öyle kalır. Yükseltme gereken hedefler
/// <b>bu arayüzün arkasındaki</b> kısa ömürlü yardımcı sürece verilir; süreç işi
/// bitirip kapanır. Böylece yükseltilmiş kod yüzeyi UI'yı, kural ayrıştırmayı ve
/// taramayı içermez.
/// </para>
/// <para>
/// Arayüz olmasının sebebi plan §10: testler gerçek UAC istemi açmadan, gerçek
/// <c>C:\Windows\Temp</c>'e dokunmadan devretme davranışını doğrulayabilmeli.
/// </para>
/// </remarks>
public interface IElevationBroker
{
    /// <summary>
    /// Yükseltmenin bu ortamda mümkün olup olmadığını söyler. <c>false</c> ise
    /// UI kalkan ikonunu "yükseltme kullanılamıyor" olarak gösterir ve hedefleri
    /// seçilemez yapar — istem açıp başarısız olmaktan iyidir.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Yükseltme gerektiren hedefleri yardımcı sürece devreder.
    /// </summary>
    /// <param name="selection">
    /// Kullanıcının onayladığı seçim; yalnızca
    /// <see cref="CleanupSelection.ElevationRequired" /> hedefleri gönderilir.
    /// </param>
    /// <param name="ct">İptal belirteci.</param>
    /// <returns>
    /// Yardımcı sürecin yanıtı. Hiçbir durumda istisna fırlatmaz: UAC reddi,
    /// süreç başlatılamaması ve kanal hatası ayrı
    /// <see cref="ElevationStatus" /> değerleriyle döner.
    /// </returns>
    Task<ElevationResponse> RunElevatedAsync(
        CleanupSelection selection,
        CancellationToken ct = default);
}

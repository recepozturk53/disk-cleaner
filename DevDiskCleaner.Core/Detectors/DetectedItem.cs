namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Tek tek onaylanması gereken bir alt öğe: bir Docker volume'ü, kullanılmayan bir
/// system-image, bir AVD snapshot'ı (plan §5).
/// </summary>
/// <remarks>
/// ★ Plan §5'in Docker volume kuralı: oturumda 43 volume'den 36'sı "kullanılmıyor"
/// görünüyordu, ama içlerinde <c>blackcave_postgres_data</c> gibi gerçek veritabanı
/// verisi vardı. Uygulama bu öğeleri <b>asla</b> toplu silme olarak sunmaz;
/// <c>docker volume prune</c> bu kategoride hiç kullanılmaz. Her öğe adıyla,
/// boyutuyla ve son kullanım tarihiyle listelenir ve her biri için ayrı onay istenir.
/// </remarks>
/// <param name="Id">
/// Yürütmede kullanılacak kimlik: volume adı, klasör adı. Komut argümanı veya yol
/// parçası olarak bu değer kullanılır.
/// </param>
/// <param name="DisplayName">Kullanıcıya gösterilen ad.</param>
/// <param name="AllocatedBytes">
/// Diskte kapladığı yer; ölçülemediyse <c>null</c>. ★ <c>0</c> ile <c>null</c>
/// karıştırılmaz: biri "boş", diğeri "bilmiyorum".
/// </param>
/// <param name="LastUsedUtc">Son kullanım/yazma zamanı; bilinmiyorsa <c>null</c>.</param>
/// <param name="Path">Öğenin diskteki yolu; komutla silinen öğelerde <c>null</c>.</param>
/// <param name="Detail">
/// Kullanıcının kararını vermesi için ek bilgi (hangi AVD kullanıyor, volume hangi
/// projeye ait görünüyor). Yoksa <c>null</c>.
/// </param>
public sealed record DetectedItem(
    string Id,
    string DisplayName,
    long? AllocatedBytes,
    DateTime? LastUsedUtc,
    string? Path = null,
    string? Detail = null)
{
    /// <summary>
    /// Boyut güvenilir ölçüldü mü? <c>false</c> ise UI "0 B" değil "ölçülemedi"
    /// göstermelidir.
    /// </summary>
    public bool IsSizeKnown => AllocatedBytes is not null;
}

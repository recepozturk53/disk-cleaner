namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Bir detector'ın makineyi inceledikten sonra vardığı sonuç (plan §5).
/// </summary>
/// <remarks>
/// ★ <see cref="Unavailable"/> ile <see cref="NotInstalled"/> bilinçli olarak
/// ayrıdır. Plan §5 / kabul kriteri 5: Docker kapalıyken <c>docker system df</c>
/// sıfır değer döndürür ve bu "temiz" gibi görünür. "Araç yok" ile "araç var ama
/// soramadım" aynı şey değildir; UI ikincisinde "0 GB" değil "ölçülemedi" gösterir.
/// </remarks>
public enum DetectionStatus
{
    /// <summary>Araç bulundu ve sorulan her şey cevaplandı; sonuç güvenilir.</summary>
    Detected,

    /// <summary>
    /// Araç bu makinede kurulu değil. Hedef gerçekten yoktur; "ölçülemedi" değil.
    /// </summary>
    NotInstalled,

    /// <summary>
    /// Araç kurulu ama durumu okunamadı (daemon kapalı, komut zaman aşımına düştü,
    /// yapılandırma dosyası bozuk). ★ Hedef silinmez: neyin kullanımda olduğu
    /// bilinmiyor.
    /// </summary>
    Unavailable,

    /// <summary>
    /// Araç kurulu, durumu okundu, ama hedefin dayandığı bilgi eksik (ör. hiçbir
    /// projeden NDK sürümü türetilemedi). ★ Hedef silinmez.
    /// </summary>
    Inconclusive
}

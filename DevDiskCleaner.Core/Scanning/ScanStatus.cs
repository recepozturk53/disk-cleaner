namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Bir hedefin tarama sonucunun güvenilirliği. Plan §4: "0 GB" ile "ölçemedim"
/// asla karıştırılmaz — kullanıcı yanlış karar verir.
/// </summary>
public enum ScanStatus
{
    /// <summary>Hedefin tamamı okundu; boyut güvenilir.</summary>
    Ok,

    /// <summary>
    /// Bazı dosya/klasörler erişim reddi nedeniyle okunamadı. Raporlanan boyut
    /// gerçek boyuttan küçüktür; UI bunu açıkça belirtmelidir.
    /// </summary>
    PartiallyDenied,

    /// <summary>Hedef yolu bu makinede yok. Kazanç 0, ölçüm hatası değil.</summary>
    NotFound,

    /// <summary>Hedef kilitli: okunamadı, boyut bilinmiyor.</summary>
    Locked,

    /// <summary>Hedefin kendi zaman sınırı aşıldı; boyut kısmi/bilinmiyor.</summary>
    TimedOut,

    /// <summary>Tarama kullanıcı tarafından iptal edildi; sonuç kısmi.</summary>
    Cancelled,

    /// <summary>
    /// Hedefin tespiti (plan §5) doğrulanamadı: araç kurulu ama durumu okunamadı
    /// (Docker daemon kapalı) ya da hangi sürümün kullanıldığı çözülemedi.
    /// </summary>
    /// <remarks>
    /// ★ Kilitlilikten ayrı bir durum: sebebi kullanıcıya doğru söylemek gerekir.
    /// "Docker kapalı" ile "dosya kilitli" farklı eylemler gerektirir — biri
    /// Docker'ı açmak, diğeri süreci kapatmak. Hedef bu durumda silinmez.
    /// </remarks>
    DetectionFailed
}

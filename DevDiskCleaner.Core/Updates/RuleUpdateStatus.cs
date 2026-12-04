namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Kural güncelleme denemesinin sonucu (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// ★ "Güncelleme yok" ile "kontrol edemedim" asla aynı şey değildir — tarama
/// tarafındaki "0 bayt" / "ölçemedim" ayrımının aynısı. Kullanıcıya kanalın sessizce
/// çalıştığını söylemek, aslında haftalardır ağ hatası aldığını gizlemek olurdu.
/// </remarks>
public enum RuleUpdateStatus
{
    /// <summary>Yeni belge indirildi, imzası doğrulandı ve önbelleğe yazıldı.</summary>
    Updated,

    /// <summary>Sunucudaki belge önbellektekiyle aynı veya daha eski; değişiklik yapılmadı.</summary>
    NoUpdate,

    /// <summary>Kanal yapılandırılmamış (gömülü açık anahtar yok); kontrol yapılmadı.</summary>
    NotConfigured,

    /// <summary>Ayarlarda kanal adresi yok; kontrol yapılmadı.</summary>
    NoChannelConfigured,

    /// <summary>Sunucuya ulaşılamadı veya yanıt okunamadı. Önbellek olduğu gibi kaldı.</summary>
    Unreachable,

    /// <summary>İndirilen zarf bozuk veya imzası geçersiz. <b>Önbellek değiştirilmedi.</b></summary>
    SignatureRejected,

    /// <summary>
    /// İndirilen belge önbellektekinden eski: geri alma (rollback) denemesi olabilir.
    /// Reddedildi.
    /// </summary>
    Rollback,

    /// <summary>Önbelleğe yazılamadı (disk/izin); indirilen belge kullanılmadı.</summary>
    CacheWriteFailed,

    /// <summary>Kontrol iptal edildi.</summary>
    Cancelled
}

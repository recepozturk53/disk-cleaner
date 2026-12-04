namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yükseltme denemesinin sonucu. Plan §4'ün kuralı burada da geçerli: "iş yapılmadı"
/// ile "yapılamadı" ayrı durumlardır — kullanıcı UAC'yi reddettiyse bu bir hata değil,
/// onun kararıdır ve öyle raporlanır.
/// </summary>
public enum ElevationStatus
{
    /// <summary>Yükseltilmiş yardımcı süreç işi yaptı ve raporunu döndürdü.</summary>
    Completed,

    /// <summary>Kullanıcı UAC istemini reddetti; hiçbir şey silinmedi.</summary>
    DeclinedByUser,

    /// <summary>
    /// Yardımcı süreç isteği reddetti (tanınmayan sürüm, bilinmeyen hedef id,
    /// eksik yazılı onay, yükseltme gerektirmeyen hedef).
    /// </summary>
    Rejected,

    /// <summary>Yardımcı süreç çalıştı ama iş iptal edildi.</summary>
    Cancelled,

    /// <summary>
    /// Yardımcı süreç başlatılamadı, kanal kurulamadı veya yanıt okunamadı.
    /// "0 bayt kazanıldı" <b>değil</b>: sonuç bilinmiyor.
    /// </summary>
    Failed,

    /// <summary>
    /// Yükseltme bu ortamda desteklenmiyor (Windows dışı, yardımcı çalıştırılabilir
    /// dosya yanında yok).
    /// </summary>
    Unavailable
}

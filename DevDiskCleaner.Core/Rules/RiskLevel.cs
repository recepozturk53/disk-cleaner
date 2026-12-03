namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Bir temizlik hedefinin risk seviyesi. UI'da renk ve varsayılan seçim durumunu
/// belirler (plan §7). Kullanıcı kuralı bir hedefin risk seviyesini düşüremez.
/// </summary>
public enum RiskLevel
{
    /// <summary>
    /// %100 türetilmiş veri; silinmesi yalnızca yeniden üretim maliyeti doğurur
    /// (ör. GPU shader önbelleği). Varsayılan olarak işaretli gelir.
    /// </summary>
    Safe,

    /// <summary>
    /// Türetilmiş ama yeniden üretimi pahalı veya bir aracın durumunu etkileyebilir
    /// (ör. kullanılmayan NDK sürümü, IDE workspace geçmişi). Sarı uyarı.
    /// </summary>
    Moderate,

    /// <summary>
    /// Kullanıcı verisi içerme ihtimali var; geri alınamaz (ör. Docker volume).
    /// Varsayılan olarak <b>işaretsiz</b>, "tümünü seç" bunları atlar ve her biri
    /// için ayrı açık onay gerekir.
    /// </summary>
    Sensitive
}

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Tek bir hedefin yürütme sonucu. Plan §8: "hiç silinmedi" ile "kısmen silindi"
/// asla aynı sonuç sayılmaz — kullanıcı neyin gerçekten yapıldığını bilmeli.
/// </summary>
public enum CleanupOutcome
{
    /// <summary>Hedefin tamamı temizlendi.</summary>
    Succeeded,

    /// <summary>
    /// Bir kısmı silindi, bir kısmı silinemedi (kilit, erişim reddi). Raporlanan
    /// kazanç gerçekleşen kadardır, hedefin tamamı kadar değil.
    /// </summary>
    PartiallySucceeded,

    /// <summary>
    /// Hedef kullanıcı tercihiyle atlandı (seçilmedi, kilitli olduğu için "Atla"
    /// seçildi veya onay verilmedi).
    /// </summary>
    Skipped,

    /// <summary>Hedef yolu yürütme anında yoktu; silinecek bir şey kalmamıştı.</summary>
    NotFound,

    /// <summary>
    /// ★ <see cref="Safety.PathGuard"/> yolu reddetti. Bu bir hata değil, korumanın
    /// çalıştığının kanıtı: hedef silinmedi ve sebebi günlüğe yazıldı.
    /// </summary>
    BlockedByGuard,

    /// <summary>Hedef denendi ve hiçbir şey silinemedi.</summary>
    Failed,

    /// <summary>Yürütme kullanıcı tarafından iptal edildi; bu hedefe sıra gelmedi.</summary>
    Cancelled
}

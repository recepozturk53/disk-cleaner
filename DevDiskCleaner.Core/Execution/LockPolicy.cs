namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Kilitli bir hedefte ne yapılacağı (plan §8). Kullanıcı seçer; uygulamanın
/// varsayılanı <see cref="Skip"/>.
/// </summary>
/// <remarks>
/// ★ Listede "süreci öldür" yoktur. Plan §8: uygulama kendi inisiyatifiyle süreç
/// öldürmez. Kullanıcı süreci kendisi kapatıp yeniden tarayabilir; uygulama kilitleyen
/// sürecin adını, pid'ini ve tam komut satırını gösterir.
/// </remarks>
public enum LockPolicy
{
    /// <summary>
    /// Varsayılan: kilitli hedef atlanır ve sonuçta "atlandı" olarak raporlanır.
    /// </summary>
    Skip,

    /// <summary>
    /// Kilide rağmen denenir. Kilitli dosyalar silinemez ve sonuç
    /// <see cref="CleanupOutcome.PartiallySucceeded"/> olur; kilitli olmayan dosyalar silinir.
    /// </summary>
    ProceedAnyway
}

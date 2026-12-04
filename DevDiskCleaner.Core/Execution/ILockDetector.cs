namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Verilen yolları hangi süreçlerin kilitlediğini bulur (plan §8). Uygulama kendi
/// inisiyatifiyle süreç öldürmez: bu bilgi kullanıcıya <b>karar vermesi</b> için sunulur.
/// </summary>
public interface ILockDetector
{
    /// <summary>
    /// Yolları kilitleyen süreçleri döndürür. Tespit başarısız olursa boş liste
    /// döner ve yürütme durmaz — kilit tespiti bir kolaylık, güvenlik kontrolü değil.
    /// </summary>
    /// <param name="paths">Kontrol edilecek yollar.</param>
    /// <param name="ct">İptal belirteci.</param>
    IReadOnlyList<LockingProcess> GetLockingProcesses(
        IReadOnlyList<string> paths,
        CancellationToken ct = default);
}

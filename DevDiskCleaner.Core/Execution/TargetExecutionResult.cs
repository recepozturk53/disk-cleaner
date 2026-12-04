using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Tek hedefin yürütme sonucu: ne yapıldı, ne kadar yer boşaldı, neden eksik kaldı.
/// </summary>
/// <param name="Target">Yürütülen hedef.</param>
/// <param name="Outcome">Sonuç.</param>
/// <param name="FreedBytes">
/// ★ Gerçekten silinen dosyaların fiziksel boyutu. Tahmin değil, silmeden hemen önce
/// ölçülen değerlerin toplamı; silinemeyen dosya bu toplama girmez.
/// </param>
/// <param name="DeletedFileCount">Silinen dosya sayısı.</param>
/// <param name="FailedFileCount">Silinemeyen dosya sayısı (kilit, erişim reddi).</param>
/// <param name="Detail">
/// Kullanıcıya gösterilebilir Türkçe açıklama: guard ret sebebi, komut çıktısı özeti
/// veya ilk hatanın mesajı. Sorun yoksa <c>null</c>.
/// </param>
/// <param name="UsedFallback">
/// Araç komutu başarısız olup elle silmeye düşüldü mü (plan §8)? Kullanıcı aracın
/// kendi komutunun çalışmadığını bilmeli: araç iç indeksi güncellenmemiş olabilir.
/// </param>
public sealed record TargetExecutionResult(
    CleanupTarget Target,
    CleanupOutcome Outcome,
    long FreedBytes,
    int DeletedFileCount,
    int FailedFileCount,
    string? Detail = null,
    bool UsedFallback = false)
{
    /// <summary>Hedefi atlanmış olarak işaretler.</summary>
    /// <param name="target">Hedef.</param>
    /// <param name="reason">Atlama sebebi (kullanıcıya gösterilir).</param>
    public static TargetExecutionResult Skip(CleanupTarget target, string reason)
        => new(target, CleanupOutcome.Skipped, 0, 0, 0, reason);

    /// <summary>
    /// Hedefi guard reddi olarak işaretler. Bu sonuç günlüğe yazılır ve UI'da
    /// gösterilir; sessizce yutulmaz.
    /// </summary>
    /// <param name="target">Hedef.</param>
    /// <param name="reason">Guard'ın ret sebebi.</param>
    public static TargetExecutionResult Blocked(CleanupTarget target, string reason)
        => new(target, CleanupOutcome.BlockedByGuard, 0, 0, 0, reason);
}

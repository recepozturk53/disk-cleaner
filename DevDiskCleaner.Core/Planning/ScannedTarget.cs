using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Planning;

/// <summary>
/// Taranmış tek hedef: kural tanımı + ölçüm sonucu (plan §2).
/// </summary>
/// <param name="Target">Kural tanımı.</param>
/// <param name="LogicalBytes">Dosya boyutlarının toplamı.</param>
/// <param name="AllocatedBytes">★ Diskte gerçekten kaplanan yer; kazanç bu değerle raporlanır.</param>
/// <param name="FileCount">Okunabilen dosya sayısı.</param>
/// <param name="LastWriteUtc">Hedefteki en yeni yazma zamanı; dosya yoksa <c>null</c>.</param>
/// <param name="Status">Ölçümün güvenilirliği.</param>
/// <param name="DeniedPathCount">Erişim reddedilen yol sayısı.</param>
/// <param name="SkippedReparsePointCount">
/// İzlenmeden atlanan junction/symlink sayısı. Pratikte çoğu zaman 0 kalır:
/// <c>EnumerationOptions.AttributesToSkip</c> reparse point'leri numaralandırmadan
/// önce eler, bu yüzden tarayıcının kendi kontrolü yalnızca o eleme atlandığında
/// sayar. "0 junction atlandı" bu nedenle "junction yok" anlamına gelmez; UI bu
/// sayıyı yalnızca pozitifken gösterir.
/// </param>
public sealed record ScannedTarget(
    CleanupTarget Target,
    long LogicalBytes,
    long AllocatedBytes,
    int FileCount,
    DateTime? LastWriteUtc,
    ScanStatus Status,
    int DeniedPathCount,
    int SkippedReparsePointCount)
{
    /// <summary>
    /// Ölçüm güvenilir mi? <c>false</c> ise UI "0 GB" değil "ölçülemedi" göstermelidir
    /// (plan §4, kabul kriteri 5).
    /// </summary>
    public bool IsMeasurementReliable => Status is ScanStatus.Ok or ScanStatus.NotFound;

    /// <summary>
    /// Mantıksal ve fiziksel boyut anlamlı ölçüde farklı mı (sparse/sıkıştırılmış dosya)?
    /// UI farkı açıklamalıdır: "512 GB (diskte 1,8 GB — sparse dosya)".
    /// </summary>
    public bool HasSparseDiscrepancy => LogicalBytes > AllocatedBytes
        && LogicalBytes - AllocatedBytes > AllocatedBytes / 100;

    /// <summary>
    /// Hedef kullanıcıya varsayılan işaretli sunulabilir mi? Ölçüm güvenilmezse veya
    /// kazanç yoksa işaretlenmez; <see cref="RiskLevel.Sensitive"/> hedefler asla.
    /// </summary>
    public bool IsSelectedByDefault => Target.IsSelectedByDefault
        && Status == ScanStatus.Ok
        && AllocatedBytes > 0;
}

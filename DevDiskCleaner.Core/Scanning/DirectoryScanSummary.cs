namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Bir klasör ağacının tarama özeti. Kazanç tahmini <see cref="AllocatedBytes"/>
/// üzerinden yapılır (plan §2).
/// </summary>
/// <param name="Path">Taranan kök.</param>
/// <param name="LogicalBytes">Mantıksal boyutların toplamı.</param>
/// <param name="AllocatedBytes">★ Diskte gerçekten kaplanan toplam.</param>
/// <param name="FileCount">Okunabilen dosya sayısı.</param>
/// <param name="LastWriteUtc">Ağaçtaki en yeni yazma zamanı; dosya yoksa <c>null</c>.</param>
/// <param name="Status">
/// Sonucun güvenilirliği. <see cref="ScanStatus.PartiallyDenied"/> ise boyut
/// gerçek boyuttan küçüktür.
/// </param>
/// <param name="DeniedPathCount">Erişim reddedilen yol sayısı.</param>
/// <param name="SkippedReparsePointCount">İzlenmeyen junction/symlink sayısı.</param>
public sealed record DirectoryScanSummary(
    string Path,
    long LogicalBytes,
    long AllocatedBytes,
    int FileCount,
    DateTime? LastWriteUtc,
    ScanStatus Status,
    int DeniedPathCount,
    int SkippedReparsePointCount)
{
    /// <summary>
    /// Mantıksal ve fiziksel boyut anlamlı ölçüde farklı mı? UI farkı açıkça
    /// belirtmelidir, yoksa kullanıcıya teslim edemeyeceği kazanç vaat edilir.
    /// </summary>
    public bool HasSparseDiscrepancy => LogicalBytes > AllocatedBytes
        && LogicalBytes - AllocatedBytes > AllocatedBytes / 100;
}

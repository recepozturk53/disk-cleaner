namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Yürütmenin tamamının raporu (plan §8 adım 4): hedef bazında sonuçlar ve diskte
/// gerçekten ölçülen boş alan değişimi.
/// </summary>
/// <param name="Results">Hedef bazında sonuçlar, yürütme sırasıyla.</param>
/// <param name="Cancelled">Yürütme iptal edildi mi? Sonuç kısmidir.</param>
/// <param name="MeasuredFreeSpaceDelta">
/// ★ Yürütme öncesi/sonrası sürücünün boş alanı arasındaki fark. Toplanan
/// <see cref="TargetExecutionResult.FreedBytes"/> değerinden ayrı tutulur: arka plandaki
/// başka süreçler de disk kullandığı için ikisi birbirini tutmaz. Ölçülemediyse <c>null</c>.
/// </param>
/// <param name="Elapsed">Yürütmenin süresi.</param>
public sealed record ExecutionReport(
    IReadOnlyList<TargetExecutionResult> Results,
    bool Cancelled,
    long? MeasuredFreeSpaceDelta,
    TimeSpan Elapsed)
{
    /// <summary>Hiçbir şey yürütülmemiş boş rapor.</summary>
    public static ExecutionReport Empty { get; } = new([], false, null, TimeSpan.Zero);

    /// <summary>
    /// Hedeflerden toplanan, gerçekten silinen fiziksel boyut. Kullanıcıya "kazanç"
    /// olarak bu değer sunulur; tahmin değil, yapılan işin toplamı.
    /// </summary>
    public long TotalFreedBytes => Results.Sum(result => result.FreedBytes);

    /// <summary>Silinen toplam dosya sayısı.</summary>
    public int TotalDeletedFileCount => Results.Sum(result => result.DeletedFileCount);

    /// <summary>Silinemeyen toplam dosya sayısı.</summary>
    public int TotalFailedFileCount => Results.Sum(result => result.FailedFileCount);

    /// <summary>Tamamen temizlenen hedefler.</summary>
    public IEnumerable<TargetExecutionResult> Succeeded =>
        Results.Where(result => result.Outcome == CleanupOutcome.Succeeded);

    /// <summary>
    /// Sorunlu sonuçlar: kısmi başarı, hata ve guard reddi. Boş değilse UI kullanıcıyı
    /// uyarır — "her şey silindi" denmez.
    /// </summary>
    public IEnumerable<TargetExecutionResult> Problems => Results.Where(result =>
        result.Outcome is CleanupOutcome.PartiallySucceeded
            or CleanupOutcome.Failed
            or CleanupOutcome.BlockedByGuard);

    /// <summary>★ Guard tarafından reddedilen hedefler. Her zaman raporlanır.</summary>
    public IEnumerable<TargetExecutionResult> BlockedByGuard =>
        Results.Where(result => result.Outcome == CleanupOutcome.BlockedByGuard);
}

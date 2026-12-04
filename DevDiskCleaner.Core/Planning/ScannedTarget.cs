using DevDiskCleaner.Core.Detectors;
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
/// <param name="Detection">
/// Detector sonucu (plan §5): korunacak sürümler, tek tek onaylanacak alt öğeler,
/// "ölçülemedi" durumu. Hedef detector istemiyorsa <c>null</c> — bu "tespit
/// başarısız" değil, "tespit gerekmiyor" demektir.
/// </param>
public sealed record ScannedTarget(
    CleanupTarget Target,
    long LogicalBytes,
    long AllocatedBytes,
    int FileCount,
    DateTime? LastWriteUtc,
    ScanStatus Status,
    int DeniedPathCount,
    int SkippedReparsePointCount,
    DetectionResult? Detection = null)
{
    /// <summary>
    /// Ölçüm güvenilir mi? <c>false</c> ise UI "0 GB" değil "ölçülemedi" göstermelidir
    /// (plan §4, kabul kriteri 5).
    /// </summary>
    public bool IsMeasurementReliable => (Status is ScanStatus.Ok or ScanStatus.NotFound)
        && (Detection?.IsMeasurementReliable ?? true);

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
        && AllocatedBytes > 0
        && IsActionable;

    /// <summary>
    /// Hedef bu makinede gerçekten silinebilir mi? Detector istemiyorsa her zaman
    /// <c>true</c>; istiyorsa yalnızca tespit başarılıysa.
    /// </summary>
    /// <remarks>
    /// ★ Tespit edilemeyen hedef silinmez: "ölçemedim" ile "silebilirim" karışmaz
    /// (plan §5). Yürütme bu bayrağa, seçim ekranı da buna bakar.
    /// </remarks>
    public bool IsActionable => Detection?.IsActionable ?? true;

    /// <summary>
    /// Tek tek onaylanacak alt öğeler (Docker volume'ü, kullanılmayan system-image);
    /// yoksa boş.
    /// </summary>
    public IReadOnlyList<DetectedItem> Items => Detection?.Items ?? [];

    /// <summary>
    /// Bu hedef tek tek onay istiyor mu? Kural <c>itemizedConsent</c> dediyse ve
    /// detector öğe bulduysa UI toplu onay sunmaz (plan §5 Docker volume kuralı).
    /// </summary>
    public bool NeedsItemizedConsent => Target.ItemizedConsent && Items.Count > 0;

    /// <summary>
    /// Detector'ın kullanıcıya göstereceği açıklaması; yoksa <c>null</c>.
    /// </summary>
    public string? DetectionNote => Detection?.Note;
}

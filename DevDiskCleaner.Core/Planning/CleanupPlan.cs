using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Planning;

/// <summary>
/// Onaya sunulan nesne (plan §7 adım 4): taranmış hedefler, kategori ağacı ve toplamlar.
/// </summary>
/// <param name="Targets">Taranmış hedefler.</param>
/// <param name="Issues">Kural yüklemede atlananlar; UI bunları ayrıca gösterir.</param>
/// <param name="Cancelled">Tarama kullanıcı tarafından iptal edildi mi? Sonuç kısmidir.</param>
public sealed record CleanupPlan(
    IReadOnlyList<ScannedTarget> Targets,
    IReadOnlyList<RuleLoadIssue> Issues,
    bool Cancelled)
{
    /// <summary>Hiç hedefi olmayan boş plan.</summary>
    public static CleanupPlan Empty { get; } = new([], [], false);

    /// <summary>
    /// Bu makinede bulunan hedefler. <see cref="ScanStatus.NotFound"/> olanlar
    /// UI'da listelenmez: kullanıcıda o araç kurulu değil.
    /// </summary>
    public IEnumerable<ScannedTarget> PresentTargets =>
        Targets.Where(target => target.Status != ScanStatus.NotFound);

    /// <summary>Bulunan hedeflerin toplam fiziksel boyutu — raporlanan kazanç tahmini.</summary>
    public long TotalAllocatedBytes => PresentTargets.Sum(target => target.AllocatedBytes);

    /// <summary>Varsayılan işaretli hedeflerin toplam fiziksel boyutu.</summary>
    public long DefaultSelectionAllocatedBytes => PresentTargets
        .Where(target => target.IsSelectedByDefault)
        .Sum(target => target.AllocatedBytes);

    /// <summary>Bulunan hedeflerdeki toplam dosya sayısı.</summary>
    public int TotalFileCount => PresentTargets.Sum(target => target.FileCount);

    /// <summary>
    /// Tam ölçülemeyen hedefler. Boş değilse UI "bazı hedefler ölçülemedi" uyarısı
    /// göstermelidir; bu bir "0 GB" sonucu değildir.
    /// </summary>
    public IEnumerable<ScannedTarget> UnreliableTargets =>
        Targets.Where(target => !target.IsMeasurementReliable);

    /// <summary>
    /// Kategori ağacı (plan §7 adım 3). Kategoriler toplam boyuta göre azalan sıralıdır:
    /// kullanıcı en büyük kazancı üstte görür.
    /// </summary>
    public IReadOnlyList<PlanCategory> Categories => PresentTargets
        .GroupBy(target => target.Target.Category, StringComparer.CurrentCulture)
        .Select(group => new PlanCategory(
            group.Key,
            [.. group.OrderByDescending(target => target.AllocatedBytes)]))
        .OrderByDescending(category => category.AllocatedBytes)
        .ToArray();
}

/// <summary>UI ağacındaki tek kategori.</summary>
/// <param name="Name">Kategori adı.</param>
/// <param name="Targets">Kategorinin hedefleri, boyuta göre azalan.</param>
public sealed record PlanCategory(string Name, IReadOnlyList<ScannedTarget> Targets)
{
    /// <summary>Kategorinin toplam fiziksel boyutu.</summary>
    public long AllocatedBytes => Targets.Sum(target => target.AllocatedBytes);

    /// <summary>
    /// Kategorinin varsayılan işaretli hedeflerinin toplamı. "Tümünü seç"
    /// <see cref="RiskLevel.Sensitive"/> hedefleri atlar (kabul kriteri 7).
    /// </summary>
    public long DefaultSelectionAllocatedBytes => Targets
        .Where(target => target.IsSelectedByDefault)
        .Sum(target => target.AllocatedBytes);

    /// <summary>Kategoride hassas hedef var mı? UI uyarı ikonu gösterir.</summary>
    public bool HasSensitiveTargets => Targets.Any(target => target.Target.Risk == RiskLevel.Sensitive);
}

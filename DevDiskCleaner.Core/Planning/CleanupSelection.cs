using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Planning;

/// <summary>
/// Kullanıcının onaya verdiği seçim (plan §7 adım 4). Yürütmeye <b>yalnızca</b> bu
/// nesne girer: serbest yol veya seçilmemiş hedef yürütülemez.
/// </summary>
/// <remarks>
/// ★ Onay kapısı burada: <see cref="RiskLevel.Sensitive"/> hedef seçiliyse
/// <see cref="TypedConfirmation"/> alanına <see cref="RequiredConfirmationWord"/>
/// yazılmadan <see cref="IsApproved"/> <c>false</c> kalır ve yürütme reddedilir.
/// </remarks>
public sealed class CleanupSelection
{
    /// <summary>Hassas hedefler için yazılması gereken onay kelimesi (plan §7).</summary>
    public const string RequiredConfirmationWord = "SİL";

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> EmptyApprovals =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlySet<string> EmptyItems =
        new HashSet<string>(StringComparer.Ordinal);

    private readonly ScannedTarget[] _targets;
    private readonly IReadOnlyDictionary<string, IReadOnlySet<string>> _approvedItems;

    /// <param name="targets">
    /// Kullanıcının işaretlediği hedefler. <see cref="ScanStatus.NotFound"/> olanlar
    /// yürütmeye alınmaz: silinecek bir şey yok.
    /// </param>
    /// <param name="typedConfirmation">
    /// Kullanıcının yazdığı onay metni; hassas hedef yoksa gereksiz.
    /// </param>
    /// <param name="lockPolicy">Kilitli hedefte ne yapılacağı; varsayılan atla.</param>
    /// <param name="approvedItems">
    /// Tek tek onay isteyen hedefler için, hedef kimliği → onaylanan öğe kimlikleri
    /// (plan §5 Docker volume kuralı). ★ Böyle bir hedef için hiç öğe onaylanmadıysa
    /// hedef seçimden <b>çıkarılır</b>: "hedefi işaretledim" tek başına "içindeki her
    /// şeyi sil" demek değildir.
    /// </param>
    public CleanupSelection(
        IEnumerable<ScannedTarget> targets,
        string? typedConfirmation = null,
        LockPolicy lockPolicy = LockPolicy.Skip,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? approvedItems = null)
    {
        ArgumentNullException.ThrowIfNull(targets);

        _approvedItems = approvedItems ?? EmptyApprovals;

        _targets =
        [
            .. targets
                .Where(target => target.Status != ScanStatus.NotFound)
                .Where(HasApprovedWork)
        ];

        TypedConfirmation = typedConfirmation;
        LockPolicy = lockPolicy;
    }

    /// <summary>Boş seçim — yürütülecek hiçbir hedef yok.</summary>
    public static CleanupSelection Empty { get; } = new([]);

    /// <summary>
    /// Yürütme sırasına dizilmiş hedefler: Safe → Moderate → Sensitive, her grupta
    /// büyük kazanç önce (plan §8 adım 2). İlk hedefler hızlı kazanç verir; kullanıcı
    /// iptal ederse en güvenli iş yapılmış olur.
    /// </summary>
    public IReadOnlyList<ScannedTarget> Targets => [.. _targets
        .OrderBy(target => (int)target.Target.Risk)
        .ThenByDescending(target => target.AllocatedBytes)];

    /// <summary>
    /// Verilen hedef için onaylanan alt öğeler. Hedef tek tek onay istemiyorsa boş
    /// küme döner (yöntem kökün tamamına uygulanır).
    /// </summary>
    /// <param name="target">Hedef.</param>
    public IReadOnlySet<string> ApprovedItemsFor(ScannedTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (!target.NeedsItemizedConsent)
        {
            return EmptyItems;
        }

        var approved = _approvedItems.GetValueOrDefault(target.Target.Id) ?? EmptyItems;

        // ★ Detector'ın bulmadığı bir kimlik onaylanmış sayılmaz: UI'dan veya kural
        // dosyasından gelen bir ad, diskte doğrulanmamış bir öğeyi silmeye yetmez.
        var known = target.Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

        return approved.Where(known.Contains).ToHashSet(StringComparer.Ordinal);
    }

    private bool HasApprovedWork(ScannedTarget target)
    {
        if (!target.NeedsItemizedConsent)
        {
            return true;
        }

        return ApprovedItemsFor(target).Count > 0;
    }

    /// <summary>Kullanıcının yazdığı onay metni.</summary>
    public string? TypedConfirmation { get; }

    /// <summary>Kilitli hedefte ne yapılacağı.</summary>
    public LockPolicy LockPolicy { get; }

    /// <summary>Seçimde açık onay gerektiren hedefler var mı?</summary>
    public bool RequiresTypedConfirmation =>
        _targets.Any(target => target.Target.NeedsExplicitConsent);

    /// <summary>Seçimdeki hedeflerin tahmini toplam kazancı (fiziksel boyut).</summary>
    public long EstimatedAllocatedBytes => _targets.Sum(target => target.AllocatedBytes);

    /// <summary>Seçimdeki dosya sayısı.</summary>
    public int FileCount => _targets.Sum(target => target.FileCount);

    /// <summary>Yönetici yetkisi gerektiren hedefler (plan §9; yürütmesi Faz 5).</summary>
    public IEnumerable<ScannedTarget> ElevationRequired =>
        _targets.Where(target => target.Target.RequiresElevation);

    /// <summary>
    /// Seçim yürütülebilir mi? Hedef yoksa veya gerekli yazılı onay eksikse hayır.
    /// </summary>
    public bool IsApproved => _targets.Length > 0 && !RequiresTypedConfirmation
        || _targets.Length > 0 && IsConfirmationValid;

    /// <summary>
    /// Yazılan onay metni doğru mu? Karşılaştırma büyük/küçük harf duyarsızdır ve
    /// baştaki/sondaki boşluk yok sayılır; kullanıcıyı klavye düzeniyle cezalandırmayız.
    /// </summary>
    public bool IsConfirmationValid => string.Equals(
        TypedConfirmation?.Trim(),
        RequiredConfirmationWord,
        StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// Yürütülemiyorsa sebebi; yürütülebiliyorsa <c>null</c>. UI bu metni aynen
    /// gösterebilir.
    /// </summary>
    public string? RejectionReason => _targets.Length switch
    {
        0 => "Seçili hedef yok.",
        _ when RequiresTypedConfirmation && !IsConfirmationValid =>
            $"Hassas hedef seçili: onaylamak için \"{RequiredConfirmationWord}\" yazın.",
        _ => null
    };
}

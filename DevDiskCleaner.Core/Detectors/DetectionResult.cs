namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Bir detector'ın tek hedef için ürettiği sonuç (plan §5). Hedefi zenginleştirir:
/// hangi sürümler korunacak, hangi alt öğeler tek tek onaylanacak, hedef bu makinede
/// gerçekten silinebilir mi.
/// </summary>
/// <remarks>
/// ★ Varsayılan güvenlidir: <see cref="KeepVersions"/> boş ve <see cref="IsActionable"/>
/// <c>false</c> olduğunda hedef silinmez. Detector'ın bir şeyi silinebilir kılması
/// için <b>açıkça</b> söylemesi gerekir; sessiz kalması "sil" anlamına gelmez.
/// </remarks>
/// <param name="Status">Detector'ın makine hakkında vardığı sonuç.</param>
/// <param name="KeepVersions">
/// <see cref="Rules.CleanupMethod.KeepVersions"/> hedefleri için <b>korunacak</b>
/// klasör adları. Kök altındaki diğer her şey silinebilir. ★ Küme boşsa hiçbir sürüm
/// silinmez (plan §5: yanlış NDK sürümünü silmek build'i kırar).
/// </param>
/// <param name="Items">
/// Tek tek onaylanacak alt öğeler (<see cref="Rules.CleanupTarget.ItemizedConsent"/>).
/// Toplu silme olarak sunulmaz.
/// </param>
/// <param name="Note">
/// Kullanıcıya gösterilecek açıklama: neden ölçülemedi, hangi sürüm neden korunuyor.
/// UI bunu hedefin yanında gösterir.
/// </param>
public sealed record DetectionResult(
    DetectionStatus Status,
    IReadOnlySet<string> KeepVersions,
    IReadOnlyList<DetectedItem> Items,
    string? Note = null)
{
    /// <summary>
    /// Araç kurulu değil: hedef bu makinede yok. Boyut "0" değil "bulunamadı" sayılır.
    /// </summary>
    /// <param name="note">Kullanıcıya gösterilecek açıklama.</param>
    public static DetectionResult NotInstalled(string note)
        => new(DetectionStatus.NotInstalled, EmptyKeep, [], note);

    /// <summary>
    /// Araç kurulu ama durumu okunamadı. ★ Hedef silinmez; UI "ölçülemedi" gösterir
    /// (kabul kriteri 5).
    /// </summary>
    /// <param name="note">Neden okunamadığı ve kullanıcının ne yapabileceği.</param>
    public static DetectionResult Unavailable(string note)
        => new(DetectionStatus.Unavailable, EmptyKeep, [], note);

    /// <summary>
    /// Durum okundu ama hedefin dayandığı bilgi eksik. ★ Hedef silinmez.
    /// </summary>
    /// <param name="note">Hangi bilginin eksik olduğu.</param>
    public static DetectionResult Inconclusive(string note)
        => new(DetectionStatus.Inconclusive, EmptyKeep, [], note);

    /// <summary>
    /// Hedef bu makinede silinebilir; detector ek bilgi taşımıyor (basit varlık tespiti).
    /// </summary>
    /// <param name="note">Kullanıcıya gösterilecek açıklama; gerekmiyorsa <c>null</c>.</param>
    public static DetectionResult Detected(string? note = null)
        => new(DetectionStatus.Detected, EmptyKeep, [], note);

    /// <summary>
    /// Korunacak sürümler çözüldü. Kök altındaki diğer sürümler silinebilir.
    /// </summary>
    /// <param name="keep">Korunacak klasör adları; boş olmamalı.</param>
    /// <param name="note">Hangi sürümün neden korunduğu — kullanıcı bunu görmeli.</param>
    public static DetectionResult WithKeep(IEnumerable<string> keep, string note)
    {
        ArgumentNullException.ThrowIfNull(keep);

        var set = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);

        // Boş küme "hepsini sil" demek olurdu; detector bir şey koruyamadıysa sonuç
        // kararsızdır, silinebilir değil.
        return set.Count == 0
            ? Inconclusive(note)
            : new DetectionResult(DetectionStatus.Detected, set, [], note);
    }

    /// <summary>
    /// Tek tek onaylanacak alt öğeler bulundu. Liste boşsa silinecek bir şey yoktur.
    /// </summary>
    /// <param name="items">Alt öğeler.</param>
    /// <param name="note">Kullanıcıya gösterilecek açıklama.</param>
    public static DetectionResult WithItems(IEnumerable<DetectedItem> items, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(items);

        return new DetectionResult(DetectionStatus.Detected, EmptyKeep, [.. items], note);
    }

    private static IReadOnlySet<string> EmptyKeep { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Hedef bu makinede gerçekten silinebilir mi? Yalnızca
    /// <see cref="DetectionStatus.Detected"/> sonucunda <c>true</c>.
    /// </summary>
    /// <remarks>
    /// Yürütme bu bayrağa bakar: <c>false</c> ise hedef atlanır ve
    /// <see cref="Note"/> kullanıcıya sebep olarak gösterilir. "Ölçemedim" asla
    /// "silebilirim" sayılmaz.
    /// </remarks>
    public bool IsActionable => Status == DetectionStatus.Detected;

    /// <summary>
    /// Ölçüm güvenilir mi? <c>false</c> ise UI boyut yerine "ölçülemedi" yazmalıdır
    /// (plan §5, kabul kriteri 5).
    /// </summary>
    public bool IsMeasurementReliable => Status is DetectionStatus.Detected
        or DetectionStatus.NotInstalled;
}

namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Tek bir temizlik hedefinin modeli (plan §2). Kural dosyasından yüklenir,
/// taramaya ve (Faz 3'te) yürütmeye bu nesne girer.
/// </summary>
/// <remarks>
/// <see cref="SafetyRationale"/> ve <see cref="Consequence"/> zorunludur ve UI'da
/// görünür (plan §7, kabul kriteri 8): kullanıcı neyi neden sildiğini bilmeli.
/// </remarks>
public sealed record CleanupTarget
{
    /// <summary>Kararlı kimlik (<c>"uv.cache"</c>, <c>"android.ndk.unused"</c>). Kural birleştirmede anahtar.</summary>
    public required string Id { get; init; }

    /// <summary>Kullanıcıya gösterilen ad.</summary>
    public required string DisplayName { get; init; }

    /// <summary>UI ağacındaki kategori (<c>"Paket Önbelleği"</c>, <c>"Android SDK"</c>).</summary>
    public required string Category { get; init; }

    /// <summary>Risk seviyesi. Kullanıcı kuralı bunu <b>düşüremez</b> (plan §6).</summary>
    public required RiskLevel Risk { get; init; }

    /// <summary>Kullanıcıya gösterilecek: NEDEN silmek güvenli.</summary>
    public required string SafetyRationale { get; init; }

    /// <summary>Silinirse ne kaybedilir / ne yavaşlar.</summary>
    public required string Consequence { get; init; }

    /// <summary>Temizleme yöntemi.</summary>
    public required CleanupMethod Method { get; init; }

    /// <summary>
    /// Bu hedefi Faz 4'te zenginleştirecek detector'ın adı (<c>"PythonToolchain"</c>);
    /// gerekmiyorsa <c>null</c>.
    /// </summary>
    public string? Detector { get; init; }

    /// <summary>
    /// Seçilmesi için ayrı, açık onay gerekir. <see cref="RiskLevel.Sensitive"/>
    /// hedeflerde <see cref="RequiresExplicitConsent"/> her zaman <c>true</c> sayılır.
    /// </summary>
    public bool RequiresExplicitConsent { get; init; }

    /// <summary>
    /// Varsayılan olarak işaretli gelir mi? <see cref="RiskLevel.Sensitive"/>
    /// hedefler asla varsayılan işaretli olmaz (plan §7, kabul kriteri 7).
    /// </summary>
    public bool EnabledByDefault { get; init; } = true;

    /// <summary>
    /// Her öğe için ayrı onay gerekir mi (Docker volume'leri gibi). Toplu silme
    /// olarak sunulmaz.
    /// </summary>
    public bool ItemizedConsent { get; init; }

    /// <summary>
    /// Bu hedefi kilitleyebilen süreç adları (<c>"uv"</c>, <c>"uvx"</c>).
    /// Faz 3'teki kilit tespitinde kullanılır.
    /// </summary>
    public IReadOnlyList<string> BlockingProcesses { get; init; } = [];

    /// <summary>Yönetici yetkisi gerektirir mi (plan §9)? Gerekiyorsa UI kalkan gösterir.</summary>
    public bool RequiresElevation { get; init; }

    /// <summary>
    /// Hedef gerçekten varsayılan işaretli gelebilir mi? Risk seviyesi
    /// <see cref="RiskLevel.Sensitive"/> ise kural ne derse desin <c>false</c>
    /// (kabul kriteri 7).
    /// </summary>
    /// <remarks>
    /// ★ <see cref="RequiresElevation"/> hedefleri de kural ne derse desin varsayılan
    /// işaretsizdir. Sebep: taramadan sonra "Temizliği Başlat"a basan kullanıcıya
    /// beklemediği bir UAC istemi çıkarmak, onayın anlamını zayıflatır. Yönetici
    /// hedefini kullanıcı <b>kendisi</b> işaretlemeli.
    /// </remarks>
    public bool IsSelectedByDefault => EnabledByDefault
        && Risk != RiskLevel.Sensitive
        && !RequiresElevation;

    /// <summary>
    /// Açık onay gerçekten gerekli mi? <see cref="RiskLevel.Sensitive"/> hedeflerde
    /// her zaman gerekir.
    /// </summary>
    public bool NeedsExplicitConsent => RequiresExplicitConsent || Risk == RiskLevel.Sensitive;
}

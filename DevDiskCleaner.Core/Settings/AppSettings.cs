using System.Text.Json.Serialization;
using DevDiskCleaner.Core.Reporting;

namespace DevDiskCleaner.Core.Settings;

/// <summary>
/// Kullanıcı ayarları (plan §11, Faz 5).
/// </summary>
/// <remarks>
/// <para>
/// ★ Ayarlar <b>güvenlik kuralını gevşetemez</b>. Burada "onay sormayı kapat",
/// "hassas hedefleri varsayılan seç", "guard'ı atla" veya "her zaman yönetici olarak
/// başla" gibi bir anahtar <b>yoktur</b> ve eklenmemelidir: plan §3 ve §9 bu
/// kapıların hepsini zorunlu kılıyor. Ayarlanabilir olanlar yalnızca kolaylık
/// tercihleri ve kaynak sınırlarıdır.
/// </para>
/// <para>
/// Bu yüzden "yazarak onayı atla" isteği bir ayar değil, bir plan değişikliği olur.
/// </para>
/// </remarks>
public sealed record AppSettings
{
    /// <summary>Şema sürümü; tanınmayan sürüm yüklenmez, varsayılanlar kullanılır.</summary>
    public const int CurrentVersion = 1;

    /// <summary>İzin verilen en küçük hedef zaman aşımı (saniye).</summary>
    public const int MinimumTargetTimeoutSeconds = 5;

    /// <summary>İzin verilen en büyük hedef zaman aşımı (saniye).</summary>
    public const int MaximumTargetTimeoutSeconds = 3600;

    /// <summary>İzin verilen en yüksek paralellik.</summary>
    public const int MaximumParallelism = 16;

    /// <inheritdoc cref="CurrentVersion" />
    [JsonPropertyName("version")]
    public int Version { get; init; } = CurrentVersion;

    /// <summary>
    /// Hedef başına tarama zaman aşımı (saniye). Yavaş disklerde artırılabilir;
    /// zaman aşımı hedefi "ölçülemedi" yapar, "0 bayt" yapmaz.
    /// </summary>
    [JsonPropertyName("targetTimeoutSeconds")]
    public int TargetTimeoutSeconds { get; init; } = 120;

    /// <summary>
    /// Eşzamanlı taranacak hedef sayısı. Tarama paraleldir; yürütme her zaman
    /// sıralıdır ve bu ayar onu etkilemez (plan §8).
    /// </summary>
    [JsonPropertyName("scanParallelism")]
    public int ScanParallelism { get; init; } = 8;

    /// <summary>Rapor kaydetmede ve panoya kopyalamada kullanılan biçim.</summary>
    [JsonPropertyName("reportFormat")]
    public ReportFormat ReportFormat { get; init; } = ReportFormat.PlainText;

    /// <summary>
    /// Yürütme sonrası rapor otomatik olarak diske yazılsın mı. Günlük (journal)
    /// bundan bağımsız olarak <b>her zaman</b> yazılır; bu yalnızca okunur raporun
    /// ek kopyasıdır.
    /// </summary>
    [JsonPropertyName("autoSaveReport")]
    public bool AutoSaveReport { get; init; }

    /// <summary>
    /// Raporların yazılacağı klasör. Boşsa <c>%LOCALAPPDATA%\DevDiskCleaner\reports</c>
    /// kullanılır.
    /// </summary>
    [JsonPropertyName("reportDirectory")]
    public string? ReportDirectory { get; init; }

    /// <summary>
    /// İmzalı kural güncelleme kanalının adresi (plan §11, Faz 6). Boşsa kanal
    /// kullanılmaz ve hiçbir ağ isteği yapılmaz.
    /// </summary>
    /// <remarks>
    /// ★ Yalnızca <c>https</c> kabul edilir; başka bir şema verilirse kanal
    /// kullanılamaz olarak bildirilir. Adresi değiştirmek güvenlik kapılarını
    /// gevşetmez: hangi adresten gelirse gelsin zarf gömülü açık anahtarla
    /// doğrulanmak zorundadır, yani kullanıcının kendi sunucusu imzalı belge
    /// üretemez.
    /// </remarks>
    [JsonPropertyName("ruleUpdateChannelUrl")]
    public string? RuleUpdateChannelUrl { get; init; }

    /// <summary>
    /// Açılışta kural güncellemesi kontrol edilsin mi. <b>Varsayılan kapalı.</b>
    /// </summary>
    /// <remarks>
    /// ★ Varsayılanın kapalı olması bilinçli: bir disk temizleyici kullanıcı
    /// istemeden internete çıkmamalı. Açık olsa bile istekte makineye veya kullanıcıya
    /// ait hiçbir bilgi gönderilmez.
    /// </remarks>
    [JsonPropertyName("checkRuleUpdatesOnStartup")]
    public bool CheckRuleUpdatesOnStartup { get; init; }

    /// <summary>Varsayılan ayarlar.</summary>
    public static AppSettings Default { get; } = new();

    /// <summary>
    /// Değerleri izin verilen aralığa çeker. Bozuk veya kötü niyetli bir ayar
    /// dosyası uygulamayı çökertmemeli, yalnızca yoksayılmalı.
    /// </summary>
    /// <remarks>
    /// ★ Sıfır veya negatif zaman aşımı taramayı anında "ölçülemedi" yapar; devasa
    /// paralellik diski kilitler. İkisi de sessizce kabul edilmez.
    /// </remarks>
    public AppSettings Normalized() => this with
    {
        Version = CurrentVersion,
        TargetTimeoutSeconds = Math.Clamp(
            TargetTimeoutSeconds <= 0 ? Default.TargetTimeoutSeconds : TargetTimeoutSeconds,
            MinimumTargetTimeoutSeconds,
            MaximumTargetTimeoutSeconds),
        ScanParallelism = Math.Clamp(
            ScanParallelism <= 0 ? Default.ScanParallelism : ScanParallelism,
            1,
            MaximumParallelism),
        ReportFormat = Enum.IsDefined(ReportFormat) ? ReportFormat : Default.ReportFormat,
        ReportDirectory = string.IsNullOrWhiteSpace(ReportDirectory) ? null : ReportDirectory,
        // ★ https olmayan veya ayrıştırılamayan adres sessizce kabul edilmez: düşürülür,
        // böylece kanal "yapılandırılmamış" olur. Yarı geçerli bir adresi tutmak,
        // kullanıcıya kanalın çalıştığını düşündürürdü.
        RuleUpdateChannelUrl = IsUsableChannelUrl(RuleUpdateChannelUrl)
            ? RuleUpdateChannelUrl!.Trim()
            : null,
        CheckRuleUpdatesOnStartup = CheckRuleUpdatesOnStartup
            && IsUsableChannelUrl(RuleUpdateChannelUrl)
    };

    /// <summary>
    /// Kanal adresi kullanılabilir mi: boş değil, mutlak ve <c>https</c>.
    /// </summary>
    /// <param name="url">Denetlenecek adres.</param>
    public static bool IsUsableChannelUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    /// <summary>Hedef zaman aşımını <see cref="TimeSpan" /> olarak verir.</summary>
    public TimeSpan TargetTimeout => TimeSpan.FromSeconds(TargetTimeoutSeconds);

    /// <summary>Raporların yazılacağı etkin klasör.</summary>
    public string EffectiveReportDirectory => ReportDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DevDiskCleaner",
        "reports");
}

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
        ReportDirectory = string.IsNullOrWhiteSpace(ReportDirectory) ? null : ReportDirectory
    };

    /// <summary>Hedef zaman aşımını <see cref="TimeSpan" /> olarak verir.</summary>
    public TimeSpan TargetTimeout => TimeSpan.FromSeconds(TargetTimeoutSeconds);

    /// <summary>Raporların yazılacağı etkin klasör.</summary>
    public string EffectiveReportDirectory => ReportDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DevDiskCleaner",
        "reports");
}

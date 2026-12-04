using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yükseltilmiş yardımcı sürece gönderilen iş emri (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// ★ Bu nesne <b>adlandırılmış kanaldan</b> gider, komut satırından değil. Sebep plan §9:
/// komut satırı argümanı her kullanıcıya görünür (<c>wmic process</c>, Görev Yöneticisi)
/// ve araya başka argüman sokulabilir. Kanal yalnızca yükselten sürecin yazdığı
/// baytları taşır.
/// </para>
/// <para>
/// ★ İstek <b>hedef id'si</b> taşır, yol taşımaz. Yardımcı süreç yolu kendi yüklediği
/// kural kümesinden çözer; böylece yükseltilmiş süreçte silinecek yola çağıran taraf
/// karar vermez. Yol gönderilebilseydi, yükseltilmiş süreç kendi guard'ından geçse bile
/// "yönetici olarak şu yolu sil" diyen bir kanal mesajı saldırı yüzeyi olurdu.
/// </para>
/// </remarks>
public sealed record ElevationRequest
{
    /// <summary>Sözleşme sürümü; yardımcı süreç tanımadığı sürümü reddeder.</summary>
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <inheritdoc cref="CurrentVersion" />
    [JsonPropertyName("version")]
    public int Version { get; init; } = CurrentVersion;

    /// <summary>
    /// Çalıştırılacak hedeflerin id'leri. Yardımcı süreç bunları kendi kural
    /// kümesinde arar; bulamadığını çalıştırmaz.
    /// </summary>
    [JsonPropertyName("targetIds")]
    public IReadOnlyList<string> TargetIds { get; init; } = [];

    /// <summary>
    /// Kullanıcının yazılı onayı (<see cref="Planning.CleanupSelection.RequiredConfirmationWord" />).
    /// Hassas hedef varsa yardımcı süreç bunu ayrıca doğrular — onay yükseltilmiş
    /// tarafta ikinci kez kontrol edilir, çağırana güvenilmez.
    /// </summary>
    [JsonPropertyName("typedConfirmation")]
    public string? TypedConfirmation { get; init; }

    /// <summary>
    /// Kilitli hedefte ne yapılacağı. Varsayılan <see cref="Execution.LockPolicy.Skip" />:
    /// yardımcı süreç de kendi inisiyatifiyle süreç öldürmez.
    /// </summary>
    [JsonPropertyName("lockPolicy")]
    public Execution.LockPolicy LockPolicy { get; init; } = Execution.LockPolicy.Skip;

    /// <summary>
    /// Çağıranın kullandığı kural dosyasının yolu — <b>yalnızca bilgi amaçlı</b>.
    /// </summary>
    /// <remarks>
    /// ★ Yükseltilmiş süreç bu yolu <b>kural yüklemek için kullanmaz</b>. Kullansaydı,
    /// kanala yazabilen taraf kendi hazırladığı bir dosyayı göstererek yönetici
    /// yetkisiyle silinecek yolu kendisi belirleyebilirdi. Yardımcı süreç kurallarını
    /// gömülü kaynaktan ve kendi hesapladığı standart kullanıcı yolundan yükler;
    /// buradaki değer yalnızca uyuşmazlığı günlüğe yazmak için taşınır.
    /// </remarks>
    [JsonPropertyName("rulesPath")]
    public string? RulesPath { get; init; }

    /// <summary>Tek satır JSON'a çevirir (kanal satır temelli çalışır).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, SerializerOptions);

    /// <summary>
    /// JSON'u ayrıştırır. <b>Ham, doğrulanmamış girdi</b> kabul edilir: bozuk metin,
    /// tanınmayan sürüm veya boş hedef listesi <c>null</c> döner — istisna fırlamaz,
    /// çünkü yardımcı süreç kötü mesajda çökmek yerine reddetmelidir.
    /// </summary>
    /// <param name="json">Kanaldan okunan satır.</param>
    public static ElevationRequest? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        ElevationRequest? request;

        try
        {
            request = JsonSerializer.Deserialize<ElevationRequest>(json, SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        if (request is null || request.Version != CurrentVersion)
        {
            return null;
        }

        // ★ Hedef id'leri burada süzülür: boş/boşluk id yok, yol ayırıcı yok.
        // Yol ayırıcısı taşıyan bir "id" kural aramasında bulunamaz ama niyeti
        // bellidir; sessizce atmak yerine isteği tümden reddediyoruz.
        if (request.TargetIds.Count == 0
            || request.TargetIds.Any(id => !IsAcceptableId(id)))
        {
            return null;
        }

        return request;
    }

    /// <summary>
    /// Kabul edilebilir hedef id'si: boş olmayan, yol ayırıcısı veya denetim
    /// karakteri taşımayan kısa metin.
    /// </summary>
    /// <param name="id">Denetlenecek id.</param>
    public static bool IsAcceptableId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128)
        {
            return false;
        }

        foreach (var character in id)
        {
            if (char.IsControl(character)
                || character is '/' or '\\' or ':' or '"' or '\'' or '%' or '&' or '|' or '<' or '>')
            {
                return false;
            }
        }

        return true;
    }
}

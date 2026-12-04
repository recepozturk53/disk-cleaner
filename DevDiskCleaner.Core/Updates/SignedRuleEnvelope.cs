using System.Text.Json.Serialization;

namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// İmzalı kural güncelleme zarfı (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// Kural güncellemesi uygulama güncellemesi gerektirmez: kanal bir JSON indirir ve
/// <see cref="DevDiskCleaner.Core.Rules.RuleLoader" /> zincirine bir kaynak olarak
/// girer. Bu, <b>uzaktan gelen bir metnin disk silme davranışını değiştirmesi</b>
/// demektir; bu yüzden zarf imzasızsa veya imza doğrulanamazsa belge <b>kullanılmaz</b>.
/// </para>
/// <para>
/// ★ <see cref="Payload" /> bilinçli olarak <b>ham metin</b> tutulur, ayrıştırılmış
/// nesne değil. İmza baytların üzerinde doğrulanır; JSON'u önce nesneye çevirip
/// sonra yeniden seri hale getirmek (canonicalization) imzayı bozar veya daha
/// kötüsü, doğrulanan bayt ile kullanılan bayt farklı olur.
/// </para>
/// <para>
/// İmza doğrulansa bile belge ayrıcalıklı değildir: <c>RuleLoader</c>'ın risk
/// düşürme engeli ve zorunlu güvenlik metinleri aynen uygulanır. İmza "bu dosya
/// yolda değiştirilmedi" der, "bu dosya güvenli" demez.
/// </para>
/// </remarks>
public sealed record SignedRuleEnvelope
{
    /// <summary>Desteklenen zarf sürümü; farklı sürüm reddedilir.</summary>
    public const int SupportedEnvelopeVersion = 1;

    /// <inheritdoc cref="SupportedEnvelopeVersion" />
    [JsonPropertyName("envelopeVersion")]
    public int EnvelopeVersion { get; init; } = SupportedEnvelopeVersion;

    /// <summary>
    /// İmzalayan anahtarın kimliği. Birden fazla yayın anahtarı olduğunda hangi
    /// açık anahtarla doğrulanacağını seçer; tanınmayan kimlik reddedilir.
    /// </summary>
    [JsonPropertyName("keyId")]
    public string? KeyId { get; init; }

    /// <summary>
    /// Yayın zamanı (UTC, ISO-8601). Geri alma (rollback) saldırısını engellemek için
    /// kullanılır: önbellekte daha yeni bir belge varsa eski belge kabul edilmez.
    /// </summary>
    [JsonPropertyName("publishedAt")]
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>
    /// Kural belgesinin <b>ham JSON metni</b>. İmza bu metnin UTF-8 baytları
    /// üzerinde doğrulanır.
    /// </summary>
    [JsonPropertyName("payload")]
    public string? Payload { get; init; }

    /// <summary>
    /// <see cref="Payload" /> üzerindeki RSA-SHA256 imzası, Base64.
    /// </summary>
    [JsonPropertyName("signature")]
    public string? Signature { get; init; }
}

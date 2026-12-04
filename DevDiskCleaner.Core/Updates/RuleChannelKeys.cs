namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Kural güncelleme kanalının gömülü güven kökü (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// ★ Buradaki açık anahtarlar <b>yayın yapılmadan önce</b> gerçek anahtarlarla
/// doldurulmalıdır. Liste boşken kanal çalışmaz: <see cref="CreateVerifier" />
/// hiçbir zarfı doğrulayamaz ve her belge <see cref="SignatureVerdict.UnknownKey" />
/// ile reddedilir. Bu bilinçli bir varsayılan — imzasız bir kanal, uzaktan gelen
/// metnin disk silme davranışını değiştirmesi demek olurdu.
/// </para>
/// <para>
/// Anahtar üretme ve imzalama: <c>tools/sign-rules.ps1</c>. Özel anahtar hiçbir
/// koşulda bu depoya veya ürün ikilisine girmez.
/// </para>
/// </remarks>
public static class RuleChannelKeys
{
    /// <summary>
    /// Tanınan yayın anahtarları: kimlik → Base64 SubjectPublicKeyInfo.
    /// </summary>
    /// <remarks>
    /// Anahtar değiştirilirken eskisi bir süre listede tutulur; yoksa güncellemeyi
    /// henüz almamış kurulumlar kanalı doğrulayamaz hale gelir.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> PublicKeys { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Örnek: ["ddc-2026-01"] = "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8A..."
        };

    /// <summary>
    /// Gömülü anahtarlarla doğrulayıcı üretir.
    /// </summary>
    /// <remarks>
    /// Anahtar listesi boşsa yine bir doğrulayıcı döner, ama her zarf reddedilir.
    /// "Doğrulayıcı yok" ile "imza geçersiz" arasında çağıran tarafta bir dal
    /// olmaması, imzayı atlayan bir kod yolunun hiç doğmaması için.
    /// </remarks>
    public static IRuleSignatureVerifier CreateVerifier() => new RsaRuleSignatureVerifier(PublicKeys);

    /// <summary>Kanal yayın için yapılandırılmış mı (en az bir açık anahtar var mı).</summary>
    public static bool IsConfigured => PublicKeys.Count > 0;
}

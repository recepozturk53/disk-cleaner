using System.Net.Http;
using DevDiskCleaner.Core.Settings;

namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Ayarlara göre kural güncelleme kontrolünü kurar ve çalıştırır (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// ★ Ağ erişimi <b>varsayılan olarak kapalıdır</b>: <see cref="AppSettings.RuleUpdateChannelUrl" />
/// boşsa veya <see cref="AppSettings.CheckRuleUpdatesOnStartup" /> kapalıysa hiçbir
/// istek yapılmaz. Bir disk temizleyicinin kullanıcı istemeden internete çıkması
/// kabul edilebilir bir varsayılan değil.
/// </para>
/// <para>
/// Gömülü açık anahtar yoksa da kontrol yapılmaz: doğrulanamayacak bir belgeyi
/// indirmenin anlamı yok.
/// </para>
/// </remarks>
public sealed class RuleUpdateService
{
    private readonly Func<HttpClient> _clientFactory;
    private readonly IRuleSignatureVerifier _verifier;
    private readonly string _cachePath;

    /// <param name="clientFactory">İstek başına istemci üretir; çağrı sonunda kapatılır.</param>
    /// <param name="verifier">İmza doğrulayıcı.</param>
    /// <param name="cachePath">Doğrulanan zarfın yazılacağı dosya.</param>
    public RuleUpdateService(
        Func<HttpClient> clientFactory,
        IRuleSignatureVerifier verifier,
        string cachePath)
    {
        ArgumentNullException.ThrowIfNull(clientFactory);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);

        _clientFactory = clientFactory;
        _verifier = verifier;
        _cachePath = cachePath;
    }

    /// <summary>Gömülü anahtarlar ve varsayılan önbellek konumuyla servis üretir.</summary>
    public static RuleUpdateService CreateDefault() => new(
        () => new HttpClient { Timeout = TimeSpan.FromSeconds(20) },
        RuleChannelKeys.CreateVerifier(),
        SignedRuleProvider.DefaultCachePath);

    /// <summary>
    /// Ayarlar izin veriyorsa kanalı yoklar. İstisna fırlatmaz.
    /// </summary>
    /// <param name="settings">Kullanıcı ayarları.</param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<RuleUpdateResult> CheckAsync(
        AppSettings settings,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Enjekte edilen doğrulayıcıya bakılır, gömülü listeye değil: testler kendi
        // anahtarını verdiğinde kontrol yapılabilmeli, üründe anahtar yoksa yapılmamalı.
        if (_verifier is RsaRuleSignatureVerifier { KnownKeyIds.Count: 0 })
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.NotConfigured,
                "Kural güncelleme kanalı bu yapıda yapılandırılmamış "
                + "(gömülü imza anahtarı yok); kontrol yapılmadı.");
        }

        if (string.IsNullOrWhiteSpace(settings.RuleUpdateChannelUrl))
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.NoChannelConfigured,
                "Ayarlarda kural güncelleme adresi yok; kontrol yapılmadı.");
        }

        if (!settings.CheckRuleUpdatesOnStartup)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.NoChannelConfigured,
                "Kural güncelleme kontrolü ayarlarda kapalı.");
        }

        using var client = _clientFactory();

        IRuleChannelSource source;

        try
        {
            source = new HttpRuleChannelSource(client, settings.RuleUpdateChannelUrl);
        }
        catch (ArgumentException exception)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.NoChannelConfigured,
                "Kural güncelleme adresi kullanılamaz: " + exception.Message);
        }

        var updateClient = new RuleUpdateClient(source, _verifier, _cachePath);

        return await updateClient.CheckAsync(ct).ConfigureAwait(false);
    }
}

using System.Text.Json;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Önbellekteki imzalı kural belgesini <see cref="RuleLoader" /> zincirine bir
/// kaynak olarak verir (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// İmza doğrulanmazsa belge <b>kullanılmaz</b> ve <see cref="RuleFormatException" />
/// fırlatılır; <c>RuleLoader</c> bunu bir <see cref="RuleLoadIssue" />'ya çevirir ve
/// diğer kaynaklarla devam eder. Yani bozuk veya kurcalanmış bir kanal dosyası
/// gömülü kuralları <b>düşürmez</b> — uygulama imzasız güncelleme yüzünden
/// temizlik yapamaz hale gelmez.
/// </para>
/// <para>
/// Kanal, kullanıcı dosyasından (<c>rules.json</c>) <b>önce</b> okunur: yerel
/// düzenlemeler uzaktan gelen güncellemenin üstünde kalmalı, aksi halde kullanıcının
/// kapattığı bir hedef bir güncellemeyle sessizce geri açılabilirdi.
/// </para>
/// </remarks>
public sealed class SignedRuleProvider : IRuleProvider
{
    private readonly string _path;
    private readonly IRuleSignatureVerifier _verifier;

    /// <param name="path">Önbelleklenmiş zarf dosyası.</param>
    /// <param name="verifier">İmza doğrulayıcı.</param>
    public SignedRuleProvider(string path, IRuleSignatureVerifier verifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(verifier);

        _path = path;
        _verifier = verifier;
    }

    /// <summary>
    /// İndirilen zarfın varsayılan konumu:
    /// <c>%LOCALAPPDATA%\DevDiskCleaner\rules-channel.json</c>.
    /// </summary>
    /// <remarks>
    /// <c>%LOCALAPPDATA%</c> (roaming değil): indirilen bir önbellek, kullanıcının
    /// makineler arası taşımak isteyeceği bir tercih değil.
    /// </remarks>
    public static string DefaultCachePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DevDiskCleaner",
        "rules-channel.json");

    /// <inheritdoc />
    public string Source => "imzalı kanal: " + _path;

    /// <summary>Gömülü anahtarlarla varsayılan konumu okuyan sağlayıcı.</summary>
    public static SignedRuleProvider CreateDefault()
        => new(DefaultCachePath, RuleChannelKeys.CreateVerifier());

    /// <inheritdoc />
    public async Task<RuleDocument?> ReadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_path))
        {
            // Kanal dosyası olmaması normal: güncelleme hiç indirilmemiş olabilir.
            return null;
        }

        string raw;

        try
        {
            raw = await File.ReadAllTextAsync(_path, ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new RuleFormatException(Source, "kanal dosyası okunamadı", exception);
        }

        SignedRuleEnvelope? envelope;

        try
        {
            envelope = RuleChannelJson.Deserialize(raw);
        }
        catch (JsonException exception)
        {
            throw new RuleFormatException(Source, "kanal zarfı geçersiz JSON", exception);
        }

        if (envelope is null)
        {
            throw new RuleFormatException(Source, "kanal zarfı boş");
        }

        var verdict = _verifier.Verify(envelope);

        if (verdict != SignatureVerdict.Valid)
        {
            throw new RuleFormatException(Source, DescribeRejection(verdict));
        }

        try
        {
            // ★ Doğrulanan baytların aynısı ayrıştırılır; yeniden seri hale getirme yok.
            var document = JsonSerializer.Deserialize<RuleDocument>(
                envelope.Payload!,
                RuleJson.Options);

            return document ?? throw new RuleFormatException(Source, "kanal belgesi boş");
        }
        catch (JsonException exception)
        {
            throw new RuleFormatException(Source, "kanal belgesi ayrıştırılamadı", exception);
        }
    }

    private static string DescribeRejection(SignatureVerdict verdict) => verdict switch
    {
        SignatureVerdict.Malformed => "kanal zarfı eksik veya bozuk; güncelleme kullanılmadı",
        SignatureVerdict.Invalid =>
            "kanal imzası geçersiz — dosya indirildikten sonra değiştirilmiş olabilir; "
            + "güncelleme kullanılmadı",
        SignatureVerdict.UnknownKey =>
            "kanal imzası tanınmayan bir anahtarla atılmış; güncelleme kullanılmadı",
        _ => "kanal imzası doğrulanamadı; güncelleme kullanılmadı"
    };
}

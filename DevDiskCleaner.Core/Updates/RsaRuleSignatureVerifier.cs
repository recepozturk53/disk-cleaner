using System.Security.Cryptography;
using System.Text;

namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Kural zarflarını RSA-SHA256 / PKCS#1 v1.5 ile doğrular (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// Yalnızca <b>açık</b> anahtar tutar. Özel anahtar üründe hiçbir yerde bulunmaz;
/// imzalama yayın makinesinde <c>tools/sign-rules.ps1</c> ile yapılır. Üründe özel
/// anahtar olsaydı, uygulamayı çözen biri kendi kural güncellemesini imzalayıp her
/// kurulumda istediği klasörü silinebilir hedef yapabilirdi.
/// </para>
/// <para>
/// Anahtar kimliğe göre aranır; böylece anahtar değiştirildiğinde eski ve yeni
/// anahtar bir süre birlikte taşınabilir ve yayın kesintisi olmaz.
/// </para>
/// </remarks>
public sealed class RsaRuleSignatureVerifier : IRuleSignatureVerifier
{
    /// <summary>İmzanın gerektirdiği en küçük anahtar uzunluğu (bit).</summary>
    public const int MinimumKeySizeBits = 2048;

    private readonly IReadOnlyDictionary<string, string> _publicKeysByKeyId;

    /// <param name="publicKeysByKeyId">
    /// Anahtar kimliği → Base64 kodlu SubjectPublicKeyInfo (DER) açık anahtar.
    /// </param>
    public RsaRuleSignatureVerifier(IReadOnlyDictionary<string, string> publicKeysByKeyId)
    {
        ArgumentNullException.ThrowIfNull(publicKeysByKeyId);

        _publicKeysByKeyId = new Dictionary<string, string>(
            publicKeysByKeyId,
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Tek anahtarla doğrulayan örnek.
    /// </summary>
    /// <param name="keyId">Anahtar kimliği.</param>
    /// <param name="publicKeyBase64">Base64 kodlu SubjectPublicKeyInfo açık anahtar.</param>
    public RsaRuleSignatureVerifier(string keyId, string publicKeyBase64)
        : this(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [keyId] = publicKeyBase64
        })
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKeyBase64);
    }

    /// <summary>Tanınan anahtar kimlikleri.</summary>
    public IReadOnlyCollection<string> KnownKeyIds => (IReadOnlyCollection<string>)_publicKeysByKeyId.Keys;

    /// <summary>
    /// Verilen metni imzalar; yalnızca testler ve <c>tools/sign-rules.ps1</c>'in
    /// doğrulaması için.
    /// </summary>
    /// <remarks>
    /// ★ Üretim kodu bunu çağırmaz: imzalama ürün ikilisinin işi değil. Burada
    /// durması, imza biçiminin (algoritma, padding, kodlama) tek bir yerde tanımlı
    /// kalmasını sağlar; doğrulayan ve imzalayan ayrı yerlerde tanımlanırsa biri
    /// değişince diğeri sessizce uyumsuz hale gelir.
    /// </remarks>
    /// <param name="payload">İmzalanacak ham JSON metni.</param>
    /// <param name="privateKey">İmzalayacak RSA anahtarı (özel anahtar içermeli).</param>
    /// <returns>Base64 imza.</returns>
    public static string CreateSignature(string payload, RSA privateKey)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(privateKey);

        var signature = privateKey.SignData(
            Encoding.UTF8.GetBytes(payload),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        return Convert.ToBase64String(signature);
    }

    /// <inheritdoc />
    public SignatureVerdict Verify(SignedRuleEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (envelope.EnvelopeVersion != SignedRuleEnvelope.SupportedEnvelopeVersion)
        {
            return SignatureVerdict.Malformed;
        }

        if (string.IsNullOrWhiteSpace(envelope.Payload)
            || string.IsNullOrWhiteSpace(envelope.Signature)
            || string.IsNullOrWhiteSpace(envelope.KeyId))
        {
            return SignatureVerdict.Malformed;
        }

        if (!_publicKeysByKeyId.TryGetValue(envelope.KeyId, out var publicKeyBase64))
        {
            return SignatureVerdict.UnknownKey;
        }

        byte[] signature;
        byte[] publicKey;

        try
        {
            signature = Convert.FromBase64String(envelope.Signature);
            publicKey = Convert.FromBase64String(publicKeyBase64);
        }
        catch (FormatException)
        {
            return SignatureVerdict.Malformed;
        }

        using var rsa = RSA.Create();

        try
        {
            rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
        }
        catch (CryptographicException)
        {
            // Gömülü anahtar bozuksa hiçbir belge kabul edilemez; bu bir yapılandırma
            // hatasıdır ama uygulamayı çökertmemeli.
            return SignatureVerdict.UnknownKey;
        }

        if (rsa.KeySize < MinimumKeySizeBits)
        {
            // Kısa anahtarla "doğrulandı" demek, doğrulamamaktan daha kötü.
            return SignatureVerdict.UnknownKey;
        }

        try
        {
            var valid = rsa.VerifyData(
                Encoding.UTF8.GetBytes(envelope.Payload),
                signature,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            return valid ? SignatureVerdict.Valid : SignatureVerdict.Invalid;
        }
        catch (CryptographicException)
        {
            return SignatureVerdict.Invalid;
        }
    }
}

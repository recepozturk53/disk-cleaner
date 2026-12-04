using System.Security.Cryptography;
using DevDiskCleaner.Core.Updates;

namespace DevDiskCleaner.Tests.Updates;

/// <summary>
/// İmza doğrulamasının testleri (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// Bu kapı, uzaktan gelen bir metnin disk silme davranışını değiştirmesini
/// engelliyor; bu yüzden hem olumlu hem de her olumsuz yol tek tek sınanır.
/// Anahtarlar testte üretilir; depoda hiçbir özel anahtar durmaz.
/// </remarks>
public sealed class RsaRuleSignatureVerifierTests
{
    private const string KeyId = "test-key-1";
    private const string Payload = """{"schemaVersion":1,"targets":[]}""";

    private static (RSA Key, string PublicKeyBase64) CreateKey(int bits = 3072)
    {
        var key = RSA.Create(bits);

        return (key, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    private static SignedRuleEnvelope Sign(RSA key, string payload, string keyId = KeyId)
        => new()
        {
            KeyId = keyId,
            PublishedAt = DateTimeOffset.UtcNow,
            Payload = payload,
            Signature = RsaRuleSignatureVerifier.CreateSignature(payload, key)
        };

    [Fact]
    public void Verify_DogruAnahtarlaImzalanmisZarfi_KabulEder()
    {
        var (key, publicKey) = CreateKey();
        using var _ = key;

        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.Valid, verifier.Verify(Sign(key, Payload)));
    }

    [Fact]
    public void Verify_PayloadDegistirilmisse_Reddeder()
    {
        var (key, publicKey) = CreateKey();
        using var _ = key;

        var envelope = Sign(key, Payload) with
        {
            // Tek karakterlik değişiklik bile imzayı bozmalı.
            Payload = """{"schemaVersion":1,"targets":[{"id":"kotu"}]}"""
        };

        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.Invalid, verifier.Verify(envelope));
    }

    [Fact]
    public void Verify_BaskaAnahtarlaImzalanmissa_Reddeder()
    {
        var (publisher, publisherPublicKey) = CreateKey();
        var (attacker, _) = CreateKey();
        using var _ = publisher;
        using var __ = attacker;

        // Saldırgan kendi anahtarıyla imzalayıp yayıncının kimliğini kullanıyor.
        var envelope = Sign(attacker, Payload);

        var verifier = new RsaRuleSignatureVerifier(KeyId, publisherPublicKey);

        Assert.Equal(SignatureVerdict.Invalid, verifier.Verify(envelope));
    }

    [Fact]
    public void Verify_TaninmayanAnahtarKimligi_UnknownKeyDoner()
    {
        var (key, publicKey) = CreateKey();
        using var _ = key;

        var envelope = Sign(key, Payload, keyId: "bilinmeyen-anahtar");
        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.UnknownKey, verifier.Verify(envelope));
    }

    [Fact]
    public void Verify_AnahtarListesiBossa_HicbirZarfiKabulEtmez()
    {
        var (key, _) = CreateKey();
        using var _unused = key;

        // RuleChannelKeys varsayılan hâli: anahtar yoksa kanal çalışmaz.
        var verifier = new RsaRuleSignatureVerifier(
            new Dictionary<string, string>(StringComparer.Ordinal));

        Assert.Equal(SignatureVerdict.UnknownKey, verifier.Verify(Sign(key, Payload)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Verify_PayloadYoksa_MalformedDoner(string? payload)
    {
        var (key, publicKey) = CreateKey();
        using var _ = key;

        var envelope = new SignedRuleEnvelope
        {
            KeyId = KeyId,
            PublishedAt = DateTimeOffset.UtcNow,
            Payload = payload,
            Signature = RsaRuleSignatureVerifier.CreateSignature(Payload, key)
        };

        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.Malformed, verifier.Verify(envelope));
    }

    [Fact]
    public void Verify_ImzaYoksa_MalformedDoner()
    {
        var (key, publicKey) = CreateKey();
        using var _ = key;

        var envelope = new SignedRuleEnvelope
        {
            KeyId = KeyId,
            PublishedAt = DateTimeOffset.UtcNow,
            Payload = Payload,
            Signature = null
        };

        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.Malformed, verifier.Verify(envelope));
    }

    [Fact]
    public void Verify_ImzaBase64Degilse_MalformedDoner()
    {
        var (key, publicKey) = CreateKey();
        using var _ = key;

        var envelope = Sign(key, Payload) with { Signature = "bu base64 değil!!" };
        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.Malformed, verifier.Verify(envelope));
    }

    [Fact]
    public void Verify_TaninmayanZarfSurumu_MalformedDoner()
    {
        var (key, publicKey) = CreateKey();
        using var _ = key;

        var envelope = Sign(key, Payload) with { EnvelopeVersion = 99 };
        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.Malformed, verifier.Verify(envelope));
    }

    [Fact]
    public void Verify_KisaAnahtar_KabulEdilmez()
    {
        // 1024 bit: imza matematiksel olarak doğrulanır ama yetersiz. "Doğrulandı"
        // demek, doğrulamamaktan daha kötü olurdu.
        var (key, publicKey) = CreateKey(bits: 1024);
        using var _ = key;

        var verifier = new RsaRuleSignatureVerifier(KeyId, publicKey);

        Assert.Equal(SignatureVerdict.UnknownKey, verifier.Verify(Sign(key, Payload)));
    }

    [Fact]
    public void Verify_GomuluAnahtarBozuksa_CokmezReddeder()
    {
        var (key, _) = CreateKey();
        using var _unused = key;

        // Geçerli Base64 ama anahtar değil: yapılandırma hatası uygulamayı çökertmemeli.
        var verifier = new RsaRuleSignatureVerifier(
            KeyId,
            Convert.ToBase64String([1, 2, 3, 4, 5]));

        Assert.Equal(SignatureVerdict.UnknownKey, verifier.Verify(Sign(key, Payload)));
    }

    [Fact]
    public void RuleChannelKeys_YapilandirilmamisBirYapidaKanaliKapatir()
    {
        // Gömülü anahtar listesi boşken kanal çalışmamalı; bu, yayın öncesi
        // varsayılanın güvenli tarafta kaldığını sabitler.
        if (RuleChannelKeys.IsConfigured)
        {
            // Gerçek anahtar eklendiyse doğrulayıcı en az bir kimlik tanır.
            Assert.NotEmpty(RuleChannelKeys.PublicKeys);

            return;
        }

        var (key, _) = CreateKey();
        using var _unused = key;

        Assert.Equal(
            SignatureVerdict.UnknownKey,
            RuleChannelKeys.CreateVerifier().Verify(Sign(key, Payload)));
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using DevDiskCleaner.Core.Updates;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Updates;

/// <summary>
/// Kural güncelleme akışının testleri (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// Odak: <b>önbellek yalnızca her kapı geçildiğinde değişir.</b> İmza geçersizse,
/// belge eskiyse, şema tanınmıyorsa veya ağ koptuysa diskteki dosya olduğu gibi
/// kalmalı — başarısız bir güncelleme çalışan bir kurulumu bozmamalı.
/// </remarks>
public sealed class RuleUpdateClientTests : IDisposable
{
    private const string KeyId = "test-key-1";

    private static readonly string ValidPayload =
        """{"schemaVersion":1,"targets":[{"id":"kanal.hedef","displayName":"Kanal hedefi","category":"Test","risk":"Safe","safetyRationale":"test","consequence":"test","method":{"type":"ClearDirectoryContents","path":"%LOCALAPPDATA%\\ddc-test"}}]}""";

    private readonly TempDirectoryFixture _temp = new();
    private readonly RSA _key = RSA.Create(3072);

    public void Dispose()
    {
        _key.Dispose();
        _temp.Dispose();
    }

    private RsaRuleSignatureVerifier Verifier => new(
        KeyId,
        Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo()));

    private string CachePath => _temp.Combine("cache", "rules-channel.json");

    private string BuildEnvelope(
        string payload,
        DateTimeOffset? publishedAt,
        string? signature = null,
        int envelopeVersion = 1)
    {
        var envelope = new SignedRuleEnvelope
        {
            EnvelopeVersion = envelopeVersion,
            KeyId = KeyId,
            PublishedAt = publishedAt,
            Payload = payload,
            Signature = signature ?? RsaRuleSignatureVerifier.CreateSignature(payload, _key)
        };

        return JsonSerializer.Serialize(envelope);
    }

    private RuleUpdateClient CreateClient(IRuleChannelSource source)
        => new(source, Verifier, CachePath);

    [Fact]
    public async Task CheckAsync_GecerliImzaliBelge_OnbellegeYazar()
    {
        var raw = BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow);
        var result = await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.Updated, result.Status);
        Assert.True(result.CacheChanged);
        Assert.False(result.IsWarning);
        Assert.True(File.Exists(CachePath));
        Assert.Equal(raw, await File.ReadAllTextAsync(CachePath));
    }

    [Fact]
    public async Task CheckAsync_ImzaGecersiz_OnbellegeDOKUNMAZ()
    {
        var existing = BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow.AddDays(-1));
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, existing);

        // Payload imzadan sonra değiştirilmiş.
        var tampered = BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow)
            .Replace("kanal.hedef", "saldirgan.hedef", StringComparison.Ordinal);

        var result = await CreateClient(FakeRuleChannelSource.Returning(tampered)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.SignatureRejected, result.Status);
        Assert.True(result.IsWarning);
        Assert.False(result.CacheChanged);
        Assert.Equal(existing, await File.ReadAllTextAsync(CachePath));
    }

    [Fact]
    public async Task CheckAsync_AyniYayinZamani_GuncellemeYokDoner()
    {
        var published = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var raw = BuildEnvelope(ValidPayload, published);

        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, raw);

        var result = await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.NoUpdate, result.Status);
        Assert.False(result.IsWarning);
        Assert.False(result.CacheChanged);
    }

    [Fact]
    public async Task CheckAsync_EskiBelge_GeriAlmaOlarakReddedilir()
    {
        var current = BuildEnvelope(ValidPayload, DateTimeOffset.Parse("2026-06-01T00:00:00Z"));
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, current);

        // Eski ama GEÇERLİ İMZALI belge: saldırgan bir güvenlik düzeltmesini geri
        // almak için eski sürümü yeniden sunabilir.
        var older = BuildEnvelope(ValidPayload, DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

        var result = await CreateClient(FakeRuleChannelSource.Returning(older)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.Rollback, result.Status);
        Assert.True(result.IsWarning);
        Assert.Equal(current, await File.ReadAllTextAsync(CachePath));
    }

    [Fact]
    public async Task CheckAsync_YayinZamaniYoksa_Reddedilir()
    {
        // publishedAt olmadan geri alma denemesi ayırt edilemez.
        var raw = BuildEnvelope(ValidPayload, publishedAt: null);

        var result = await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.SignatureRejected, result.Status);
        Assert.False(File.Exists(CachePath));
    }

    [Fact]
    public async Task CheckAsync_AgaUlasilamiyor_OnbellegiKorur()
    {
        var existing = BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow);
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, existing);

        var result = await CreateClient(FakeRuleChannelSource.Unreachable()).CheckAsync();

        Assert.Equal(RuleUpdateStatus.Unreachable, result.Status);
        Assert.True(result.IsWarning);
        Assert.Equal(existing, await File.ReadAllTextAsync(CachePath));
    }

    [Fact]
    public async Task CheckAsync_BOMluZarf_KabulEdilir()
    {
        // ★ Windows PowerShell'in `Set-Content -Encoding utf8` seçeneği BOM yazar.
        // Tolerans olmadan doğru imzalı bir zarf "geçersiz JSON" diye reddedilirdi:
        // güncelleme hiçbir kurulumda uygulanmaz, sebebi de imza hatası gibi görünür.
        var raw = '﻿' + BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow);

        var result = await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.Updated, result.Status);
    }

    [Fact]
    public async Task CheckAsync_BOMluOnbellek_GeriAlmaKorumasiCalisir()
    {
        // Önbellek BOM'lu okunamazsa publishedAt görünmez ve geri alma koruması
        // sessizce devre dışı kalır.
        var current = BuildEnvelope(ValidPayload, DateTimeOffset.Parse("2026-06-01T00:00:00Z"));
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, '﻿' + current);

        var older = BuildEnvelope(ValidPayload, DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var result = await CreateClient(FakeRuleChannelSource.Returning(older)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.Rollback, result.Status);
    }

    [Fact]
    public async Task CheckAsync_BozukZarfJson_Reddedilir()
    {
        var result = await CreateClient(FakeRuleChannelSource.Returning("{ bu json değil"))
            .CheckAsync();

        Assert.Equal(RuleUpdateStatus.SignatureRejected, result.Status);
        Assert.False(File.Exists(CachePath));
    }

    [Fact]
    public async Task CheckAsync_ImzaliAmaBozukPayload_OnbellegeYazilmaz()
    {
        // Yayıncı yanlışlıkla bozuk bir dosya imzalarsa, onu önbelleğe yazmak
        // kanalı bir sonraki açılışta kullanılamaz hale getirir.
        var raw = BuildEnvelope("{ bu da json değil", DateTimeOffset.UtcNow);

        var result = await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.SignatureRejected, result.Status);
        Assert.False(File.Exists(CachePath));
    }

    [Fact]
    public async Task CheckAsync_DesteklenmeyenSemaSurumu_Reddedilir()
    {
        var raw = BuildEnvelope(
            """{"schemaVersion":99,"targets":[]}""",
            DateTimeOffset.UtcNow);

        var result = await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.SignatureRejected, result.Status);
        Assert.Contains("şema sürümü", result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(CachePath));
    }

    [Fact]
    public async Task CheckAsync_BozukOnbellek_DogrulanmisBelgeyleDuzeltilir()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, "bozuk içerik");

        var raw = BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow);
        var result = await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.Equal(RuleUpdateStatus.Updated, result.Status);
        Assert.Equal(raw, await File.ReadAllTextAsync(CachePath));
    }

    [Fact]
    public async Task CheckAsync_IptalEdilirse_CancelledDoner()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var raw = BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow);
        var result = await CreateClient(FakeRuleChannelSource.Returning(raw))
            .CheckAsync(cts.Token);

        Assert.Equal(RuleUpdateStatus.Cancelled, result.Status);
        Assert.False(File.Exists(CachePath));
    }

    [Fact]
    public async Task CheckAsync_BasarisizYazmaSonrasi_GeciciDosyaBirakmaz()
    {
        var raw = BuildEnvelope(ValidPayload, DateTimeOffset.UtcNow);
        await CreateClient(FakeRuleChannelSource.Returning(raw)).CheckAsync();

        Assert.False(File.Exists(CachePath + ".tmp"));
    }

    [Fact]
    public async Task CheckAsync_TaninmayanAnahtar_Reddedilir()
    {
        using var other = RSA.Create(3072);

        var payload = ValidPayload;
        var envelope = new SignedRuleEnvelope
        {
            KeyId = KeyId,
            PublishedAt = DateTimeOffset.UtcNow,
            Payload = payload,
            Signature = RsaRuleSignatureVerifier.CreateSignature(payload, other)
        };

        var result = await CreateClient(
                FakeRuleChannelSource.Returning(JsonSerializer.Serialize(envelope)))
            .CheckAsync();

        Assert.Equal(RuleUpdateStatus.SignatureRejected, result.Status);
        Assert.False(File.Exists(CachePath));
    }
}

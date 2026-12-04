using System.Security.Cryptography;
using System.Text.Json;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Updates;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Updates;

/// <summary>
/// İmzalı kanalın <see cref="RuleLoader" /> zinciriyle birleşmesinin testleri
/// (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// En önemli davranış: <b>bozuk veya kurcalanmış bir kanal dosyası gömülü kuralları
/// düşürmez.</b> Düşürseydi, tek bir bozuk dosya uygulamayı temizlik yapamaz hale
/// getirebilirdi — ve daha kötüsü, bunu sessizce yapardı.
/// </remarks>
public sealed class SignedRuleProviderTests : IDisposable
{
    private const string KeyId = "test-key-1";

    private static readonly string ChannelPayload =
        """{"schemaVersion":1,"targets":[{"id":"kanal.hedef","displayName":"Kanal hedefi","category":"Kanal","risk":"Safe","safetyRationale":"kanaldan geldi","consequence":"yeniden indirilir","method":{"type":"ClearDirectoryContents","path":"%LOCALAPPDATA%\\ddc-kanal-test"}}]}""";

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

    private string WriteEnvelope(string fileName, string payload, bool validSignature = true)
    {
        var envelope = new SignedRuleEnvelope
        {
            KeyId = KeyId,
            PublishedAt = DateTimeOffset.UtcNow,
            Payload = payload,
            Signature = validSignature
                ? RsaRuleSignatureVerifier.CreateSignature(payload, _key)
                : Convert.ToBase64String(new byte[384])
        };

        var path = _temp.Combine(fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(envelope));

        return path;
    }

    [Fact]
    public async Task ReadAsync_DosyaYoksa_NullDoner()
    {
        var provider = new SignedRuleProvider(_temp.Combine("yok.json"), Verifier);

        Assert.Null(await provider.ReadAsync());
    }

    [Fact]
    public async Task ReadAsync_GecerliImza_BelgeyiDondurur()
    {
        var path = WriteEnvelope("gecerli.json", ChannelPayload);
        var provider = new SignedRuleProvider(path, Verifier);

        var document = await provider.ReadAsync();

        Assert.NotNull(document);
        Assert.Equal(1, document.SchemaVersion);
        Assert.Single(document.Targets);
        Assert.Equal("kanal.hedef", document.Targets[0].Id);
    }

    [Fact]
    public async Task ReadAsync_BOMluDosya_Okunur()
    {
        // İmzalama aracı BOM'suz yazıyor, ama editörden geçen bir dosya BOM
        // kazanabilir; bu, imzayı bozmadığı için reddedilmemeli.
        var path = _temp.Combine("bomlu.json");
        var envelope = new SignedRuleEnvelope
        {
            KeyId = KeyId,
            PublishedAt = DateTimeOffset.UtcNow,
            Payload = ChannelPayload,
            Signature = RsaRuleSignatureVerifier.CreateSignature(ChannelPayload, _key)
        };

        await File.WriteAllTextAsync(path, '﻿' + JsonSerializer.Serialize(envelope));

        var document = await new SignedRuleProvider(path, Verifier).ReadAsync();

        Assert.NotNull(document);
        Assert.Single(document.Targets);
    }

    [Fact]
    public async Task ReadAsync_GecersizImza_RuleFormatExceptionFirlatir()
    {
        var path = WriteEnvelope("gecersiz.json", ChannelPayload, validSignature: false);
        var provider = new SignedRuleProvider(path, Verifier);

        var exception = await Assert.ThrowsAsync<RuleFormatException>(
            () => provider.ReadAsync());

        Assert.Contains("imza", exception.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadAsync_TaninmayanAnahtar_Reddeder()
    {
        var path = WriteEnvelope("yabanci.json", ChannelPayload);

        // Doğrulayıcı bu anahtar kimliğini tanımıyor.
        var provider = new SignedRuleProvider(
            path,
            new RsaRuleSignatureVerifier("baska-anahtar", Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo())));

        await Assert.ThrowsAsync<RuleFormatException>(() => provider.ReadAsync());
    }

    [Fact]
    public async Task RuleLoader_GecerliKanal_GomuluKurallaraEkler()
    {
        var path = WriteEnvelope("ek.json", ChannelPayload);

        var loader = new RuleLoader(
        [
            new BuiltInRules(),
            new SignedRuleProvider(path, Verifier)
        ]);

        var ruleSet = await loader.LoadAsync();

        Assert.Contains(ruleSet.Targets, target => target.Id == "kanal.hedef");
        Assert.True(ruleSet.Targets.Count > 1);
    }

    [Fact]
    public async Task RuleLoader_KurcalanmisKanal_GomuluKurallariDUSURMEZ()
    {
        var path = WriteEnvelope("kurcalanmis.json", ChannelPayload, validSignature: false);

        var embeddedOnly = await new RuleLoader([new BuiltInRules()]).LoadAsync();

        var loader = new RuleLoader(
        [
            new BuiltInRules(),
            new SignedRuleProvider(path, Verifier)
        ]);

        var ruleSet = await loader.LoadAsync();

        // ★ Gömülü hedeflerin hepsi hâlâ burada; yalnızca kanal hedefi yok.
        Assert.Equal(embeddedOnly.Targets.Count, ruleSet.Targets.Count);
        Assert.DoesNotContain(ruleSet.Targets, target => target.Id == "kanal.hedef");

        // Ve sessizce yutulmadı: kullanıcı neden olmadığını görebilmeli.
        var issue = Assert.Single(ruleSet.Issues);
        Assert.Contains("imza", issue.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RuleLoader_Kanal_RiskDusuremez()
    {
        // ★ İmza "değiştirilmedi" der, "güvenli" demez: imzalı bir kanal belgesi de
        // risk düşürme engelinden geçer. Aksi halde kanal, veri içeren bir hedefi
        // "tümünü seç" kapsamına sokabilirdi.
        var downgrade =
            """{"schemaVersion":1,"targets":[{"id":"hassas.hedef","risk":"Safe"}]}""";

        var sensitive =
            """{"schemaVersion":1,"targets":[{"id":"hassas.hedef","displayName":"Hassas","category":"Test","risk":"Sensitive","safetyRationale":"veri içerir","consequence":"veri kaybı","method":{"type":"DeleteDirectory","path":"%LOCALAPPDATA%\\ddc-hassas-test"}}]}""";

        var basePath = _temp.Combine("temel.json");
        await File.WriteAllTextAsync(basePath, sensitive);

        var channelPath = WriteEnvelope("dusurme.json", downgrade);

        var loader = new RuleLoader(
        [
            new FileRuleProvider(basePath),
            new SignedRuleProvider(channelPath, Verifier)
        ]);

        var ruleSet = await loader.LoadAsync();

        var target = Assert.Single(ruleSet.Targets);
        Assert.Equal(RiskLevel.Sensitive, target.Risk);
        Assert.False(target.IsSelectedByDefault);
        Assert.Contains(ruleSet.Issues, issue => issue.Reason.Contains("düşürülemez", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RuleLoader_Kanal_ZorunluGuvenlikMetinleriniAtlayamaz()
    {
        // Kanal yeni bir hedef eklerken safetyRationale/consequence yazmazsa hedef
        // listelenmez: kullanıcı "neden güvenli" sorusunu cevaplayamayacağı bir
        // hedefi onaylayamaz (kabul kriteri 8).
        var missingTexts =
            """{"schemaVersion":1,"targets":[{"id":"metinsiz","displayName":"Metinsiz","category":"Test","risk":"Safe","method":{"type":"DeleteDirectory","path":"%LOCALAPPDATA%\\ddc-metinsiz"}}]}""";

        var path = WriteEnvelope("metinsiz.json", missingTexts);

        var ruleSet = await new RuleLoader([new SignedRuleProvider(path, Verifier)])
            .LoadAsync();

        Assert.Empty(ruleSet.Targets);
        Assert.Contains(
            ruleSet.Issues,
            issue => issue.Reason.Contains("safetyRationale", StringComparison.Ordinal));
    }

    [Fact]
    public void DefaultCachePath_LocalAppDataAltinda()
    {
        // Roaming değil: indirilen bir önbellek makineler arası taşınmamalı.
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.StartsWith(localAppData, SignedRuleProvider.DefaultCachePath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("rules-channel.json", SignedRuleProvider.DefaultCachePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RuleLoader_KanalKullaniciDosyasindanONCEOkunur()
    {
        // ★ Kullanıcının kapattığı bir hedef, kanal güncellemesiyle geri açılmamalı.
        var channelPath = WriteEnvelope("sira.json", ChannelPayload);

        var userRules = _temp.Combine("kullanici.json");
        await File.WriteAllTextAsync(
            userRules,
            """{"schemaVersion":1,"targets":[{"id":"kanal.hedef","enabled":false}]}""");

        var loader = new RuleLoader(
        [
            new SignedRuleProvider(channelPath, Verifier),
            new FileRuleProvider(userRules)
        ]);

        var ruleSet = await loader.LoadAsync();

        Assert.DoesNotContain(ruleSet.Targets, target => target.Id == "kanal.hedef");
    }
}

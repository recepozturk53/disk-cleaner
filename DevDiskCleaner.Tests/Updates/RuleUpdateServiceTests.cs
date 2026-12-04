using System.Net.Http;
using System.Security.Cryptography;
using DevDiskCleaner.Core.Settings;
using DevDiskCleaner.Core.Updates;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Updates;

/// <summary>
/// Kanal servisinin ayarlara uyumunun testleri (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// ★ Odak: <b>ağ erişimi varsayılan olarak kapalı.</b> Bir disk temizleyici kullanıcı
/// istemeden internete çıkmamalı; aşağıdaki testler hiçbir ağ isteği yapılmadığını
/// (ulaşılamaz bir adres verilse bile sonucun "kontrol yapılmadı" olduğunu) sabitler.
/// </remarks>
public sealed class RuleUpdateServiceTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly RSA _key = RSA.Create(3072);

    public void Dispose()
    {
        _key.Dispose();
        _temp.Dispose();
    }

    private RuleUpdateService CreateService(IRuleSignatureVerifier? verifier = null)
        => new(
            () => new HttpClient(),
            verifier ?? new RsaRuleSignatureVerifier(
                "test-key-1",
                Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo())),
            _temp.Combine("rules-channel.json"));

    [Fact]
    public async Task CheckAsync_VarsayilanAyarlar_HicbirIstekYapmaz()
    {
        var result = await CreateService().CheckAsync(AppSettings.Default);

        Assert.Equal(RuleUpdateStatus.NoChannelConfigured, result.Status);
        Assert.False(result.IsWarning);
    }

    [Fact]
    public async Task CheckAsync_AdresVarAmaKontrolKapali_IstekYapmaz()
    {
        var settings = AppSettings.Default with
        {
            RuleUpdateChannelUrl = "https://example.invalid/rules.json",
            CheckRuleUpdatesOnStartup = false
        };

        var result = await CreateService().CheckAsync(settings);

        Assert.Equal(RuleUpdateStatus.NoChannelConfigured, result.Status);
    }

    [Fact]
    public async Task CheckAsync_GomuluAnahtarYok_KontrolYapmaz()
    {
        var settings = AppSettings.Default with
        {
            RuleUpdateChannelUrl = "https://example.invalid/rules.json",
            CheckRuleUpdatesOnStartup = true
        };

        var verifier = new RsaRuleSignatureVerifier(
            new Dictionary<string, string>(StringComparer.Ordinal));

        var result = await CreateService(verifier).CheckAsync(settings);

        Assert.Equal(RuleUpdateStatus.NotConfigured, result.Status);
    }

    [Fact]
    public async Task CheckAsync_HttpAdres_Reddedilir()
    {
        // Normalized() düz HTTP adresini düşürür; servise doğrudan verilse de
        // kullanılamaz olarak bildirilmeli.
        var settings = AppSettings.Default with
        {
            RuleUpdateChannelUrl = "http://example.invalid/rules.json",
            CheckRuleUpdatesOnStartup = true
        };

        var result = await CreateService().CheckAsync(settings);

        Assert.Equal(RuleUpdateStatus.NoChannelConfigured, result.Status);
    }
}

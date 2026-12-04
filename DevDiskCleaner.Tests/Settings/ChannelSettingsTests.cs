using DevDiskCleaner.Core.Settings;

namespace DevDiskCleaner.Tests.Settings;

/// <summary>
/// Kural güncelleme kanalı ayarlarının testleri (plan §11, Faz 6).
/// </summary>
public sealed class ChannelSettingsTests
{
    [Fact]
    public void Varsayilan_AgErisimi_Kapali()
    {
        // ★ Bir disk temizleyici kullanıcı istemeden internete çıkmamalı.
        Assert.Null(AppSettings.Default.RuleUpdateChannelUrl);
        Assert.False(AppSettings.Default.CheckRuleUpdatesOnStartup);
    }

    [Fact]
    public void Normalized_HttpsAdresi_Korur()
    {
        var settings = (AppSettings.Default with
        {
            RuleUpdateChannelUrl = "  https://example.invalid/rules.json  ",
            CheckRuleUpdatesOnStartup = true
        }).Normalized();

        Assert.Equal("https://example.invalid/rules.json", settings.RuleUpdateChannelUrl);
        Assert.True(settings.CheckRuleUpdatesOnStartup);
    }

    [Theory]
    [InlineData("http://example.invalid/rules.json")]
    [InlineData("ftp://example.invalid/rules.json")]
    [InlineData("file:///C:/rules.json")]
    [InlineData("bu adres değil")]
    [InlineData("   ")]
    public void Normalized_KullanilamazAdresi_Dusurur(string url)
    {
        // ★ Yarı geçerli bir adresi tutmak, kullanıcıya kanalın çalıştığını
        // düşündürürdü. Düşürülür ve kanal "yapılandırılmamış" olur.
        var settings = (AppSettings.Default with
        {
            RuleUpdateChannelUrl = url,
            CheckRuleUpdatesOnStartup = true
        }).Normalized();

        Assert.Null(settings.RuleUpdateChannelUrl);
        Assert.False(settings.CheckRuleUpdatesOnStartup);
    }

    [Fact]
    public void Normalized_AdresYokkenKontrolAcikKalmaz()
    {
        var settings = (AppSettings.Default with { CheckRuleUpdatesOnStartup = true })
            .Normalized();

        Assert.False(settings.CheckRuleUpdatesOnStartup);
    }

    [Fact]
    public void Ayarlar_GuvenlikKapisiGevsetmez()
    {
        // ★ Faz 6'nın eklediği iki alan da bir güvenlik kapısını gevşetmiyor:
        // kanal adresini değiştirmek imza zorunluluğunu kaldırmaz. Bu test, ileride
        // "onayı atla" türü bir anahtarın sessizce eklenmesini zorlaştırır.
        var properties = typeof(AppSettings)
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        Assert.DoesNotContain("SkipConfirmation", properties);
        Assert.DoesNotContain("AlwaysElevate", properties);
        Assert.DoesNotContain("SelectSensitiveByDefault", properties);
        Assert.DoesNotContain("SkipSignatureVerification", properties);
        Assert.DoesNotContain("TrustUnsignedRules", properties);
    }

    [Theory]
    [InlineData("https://example.invalid/rules.json", true)]
    [InlineData("HTTPS://example.invalid/rules.json", true)]
    [InlineData("http://example.invalid/rules.json", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsUsableChannelUrl_SemayiDenetler(string? url, bool expected)
        => Assert.Equal(expected, AppSettings.IsUsableChannelUrl(url));
}

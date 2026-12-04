using System.Net.Http;
using DevDiskCleaner.Core.Updates;

namespace DevDiskCleaner.Tests.Updates;

/// <summary>
/// Kanal adresinin denetimi (plan §11, Faz 6). Hiçbir test ağa çıkmaz.
/// </summary>
public sealed class HttpRuleChannelSourceTests
{
    [Theory]
    [InlineData("http://example.invalid/rules.json")]
    [InlineData("ftp://example.invalid/rules.json")]
    [InlineData("file:///C:/rules.json")]
    public void Kurucu_HttpsOlmayanAdresi_Reddeder(string url)
    {
        using var client = new HttpClient();

        // ★ Düz HTTP: imza içeriği korur ama kanalın adresini ve sürümünü ağdaki
        // herkese açar ve yanlış bir güven hissi verir.
        Assert.Throws<ArgumentException>(() => new HttpRuleChannelSource(client, url));
    }

    [Theory]
    [InlineData("bu adres değil")]
    [InlineData("/yalnizca/yol")]
    public void Kurucu_GecersizAdresi_Reddeder(string url)
    {
        using var client = new HttpClient();

        Assert.Throws<ArgumentException>(() => new HttpRuleChannelSource(client, url));
    }

    [Fact]
    public void Kurucu_HttpsAdresi_KabulEder()
    {
        using var client = new HttpClient();

        var source = new HttpRuleChannelSource(client, "https://example.invalid/rules.json");

        Assert.Equal("https://example.invalid/rules.json", source.Location);
    }

    [Fact]
    public void MaximumResponseBytes_MakulBirSinir()
    {
        // Kanal bir kural dosyası taşır; gigabaytlık yanıt yalnızca belleği tüketir.
        Assert.InRange(HttpRuleChannelSource.MaximumResponseBytes, 64 * 1024, 16 * 1024 * 1024);
    }
}

using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Updates;

namespace DevDiskCleaner.Tests.Updates;

/// <summary>
/// Kanalın gerçek kural zincirine bağlanmış olduğunu doğrular (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// Faz 6'nın asıl kabulü: imzalı kanal <b>kullanılıyor</b>. Sağlayıcı yazılıp
/// <see cref="RuleLoader.CreateDefault" /> zincirine eklenmezse tüm Faz 6 kodu
/// ölü kod olur ve bunu hiçbir birim testi yakalamaz.
/// </remarks>
public sealed class ChannelWiringTests
{
    [Fact]
    public void CreateDefault_ImzaliKanaliZincireEkler()
    {
        var sources = DescribeDefaultChain();

        Assert.Contains(sources, source => source.StartsWith("imzalı kanal:", StringComparison.Ordinal));
    }

    [Fact]
    public void CreateDefault_KanalGomuluKurallardanSONRAGelir()
    {
        // Gömülü kurallar temel; kanal onları günceller.
        var sources = DescribeDefaultChain();

        var embedded = sources.ToList().FindIndex(source => source == "gömülü");
        var channel = sources.ToList().FindIndex(source => source.StartsWith("imzalı kanal:", StringComparison.Ordinal));

        Assert.InRange(embedded, 0, int.MaxValue);
        Assert.InRange(channel, 0, int.MaxValue);
        Assert.True(embedded < channel, "Gömülü kurallar kanaldan önce okunmalı.");
    }

    [Fact]
    public void CreateDefault_KanalKullaniciDosyasindanONCEGelir()
    {
        // ★ Kullanıcının kapattığı bir hedef, kanal güncellemesiyle sessizce geri
        // açılmamalı; bu yüzden kullanıcı dosyası en sonda okunur.
        var sources = DescribeDefaultChain().ToList();

        var channel = sources.FindIndex(source => source.StartsWith("imzalı kanal:", StringComparison.Ordinal));
        var user = sources.FindIndex(source => source.EndsWith("rules.json", StringComparison.OrdinalIgnoreCase)
            && !source.StartsWith("imzalı kanal:", StringComparison.Ordinal));

        Assert.InRange(channel, 0, int.MaxValue);
        Assert.InRange(user, 0, int.MaxValue);
        Assert.True(channel < user, "Kanal, kullanıcı dosyasından önce okunmalı.");
    }

    [Fact]
    public void CreateDefault_KanalOnbellegiVarsayilanKonumdan()
    {
        var sources = DescribeDefaultChain();

        Assert.Contains(sources, source => source == "imzalı kanal: " + SignedRuleProvider.DefaultCachePath);
    }

    private static IReadOnlyList<string> DescribeDefaultChain()
    {
        // RuleLoader sağlayıcıları açığa çıkarmıyor; kaynak adları özel alandan okunur.
        var field = typeof(RuleLoader).GetField(
            "_providers",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(field);

        var providers = (IReadOnlyList<IRuleProvider>)field!.GetValue(RuleLoader.CreateDefault())!;

        return [.. providers.Select(provider => provider.Source)];
    }
}

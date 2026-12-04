using DevDiskCleaner.Core.Execution;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>Araç komutu çalıştırmanın testleri (plan §8).</summary>
public sealed class CommandExecutorTests
{
    [Fact]
    public async Task Basarili_komut_cikis_kodu_sifir_dondurur()
    {
        var result = await new CommandExecutor().RunAsync("cmd.exe", "/c exit 0");

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task Basarisiz_komut_cikis_kodunu_bildirir()
    {
        var result = await new CommandExecutor().RunAsync("cmd.exe", "/c exit 3");

        Assert.False(result.Succeeded);
        Assert.Equal(3, result.ExitCode);
    }

    [Fact]
    public async Task Kurulu_olmayan_arac_istisna_firlatmaz()
    {
        var result = await new CommandExecutor()
            .RunAsync("ddc-bu-arac-yok.exe", "cache clean");

        // Araç kurulu değilse hedef fallback'e düşer; yürütme durmaz.
        Assert.False(result.Succeeded);
        Assert.Equal(-1, result.ExitCode);
        Assert.NotNull(result.Message);
    }

    [Fact]
    public async Task Komut_ciktisi_mesaja_girer()
    {
        var result = await new CommandExecutor().RunAsync("cmd.exe", "/c echo temizlendi");

        Assert.True(result.Succeeded);
        Assert.Contains("temizlendi", result.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Zaman_asimi_komutu_sonlandirir()
    {
        var result = await new CommandExecutor()
            .RunAsync("cmd.exe", "/c ping -n 20 127.0.0.1", TimeSpan.FromMilliseconds(300));

        Assert.False(result.Succeeded);
        Assert.Equal("komut zaman aşımına uğradı", result.Message);
    }

    [Fact]
    public async Task Iptal_komutu_sonlandirir()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var result = await new CommandExecutor().RunAsync(
            "cmd.exe",
            "/c ping -n 20 127.0.0.1",
            TimeSpan.FromSeconds(30),
            cancellation.Token);

        Assert.False(result.Succeeded);
        Assert.Equal("komut iptal edildi", result.Message);
    }

    [Fact]
    public void Argumanlar_tirnaga_saygi_duyarak_parcalanir()
    {
        var parts = CommandExecutor.SplitArguments("cache clean --dir \"C:\\yol icinde bosluk\"");

        // Kabuk çağrılmadığı için ayırma burada yapılır; boşluklu yol tek argüman kalmalı.
        Assert.Equal(["cache", "clean", "--dir", @"C:\yol icinde bosluk"], parts);
    }

    [Fact]
    public void Bos_arguman_dizesi_bos_liste_verir()
    {
        Assert.Empty(CommandExecutor.SplitArguments("   "));
    }
}

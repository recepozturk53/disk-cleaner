using System.Text;
using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;

namespace DevDiskCleaner.Tests.Elevation;

/// <summary>
/// Kanal sözleşmesinin testleri (plan §9). Yükseltilmiş süreç <b>ham, güvenilmez</b>
/// girdi okur; bu yüzden ayrıştırma her bozuk durumda reddetmeli, çökmemeli.
/// </summary>
public sealed class ElevationContractTests
{
    [Fact]
    public void Gecerli_istek_gidip_gelir()
    {
        var request = new ElevationRequest
        {
            TargetIds = ["windows.temp", "windows.cbs-logs"],
            TypedConfirmation = "SİL",
            LockPolicy = LockPolicy.Skip,
            RulesPath = @"C:\Users\x\AppData\Roaming\DevDiskCleaner\rules.json"
        };

        var parsed = ElevationRequest.TryParse(request.ToJson());

        Assert.NotNull(parsed);
        Assert.Equal(request.TargetIds, parsed.TargetIds);
        Assert.Equal("SİL", parsed.TypedConfirmation);
        Assert.Equal(request.RulesPath, parsed.RulesPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bu json degil")]
    [InlineData("{")]
    [InlineData("[]")]
    public void Bozuk_metin_reddedilir_istisna_firlamaz(string? json)
        => Assert.Null(ElevationRequest.TryParse(json));

    [Fact]
    public void Tanimayan_sozlesme_surumu_reddedilir()
    {
        // İleri bir sürümün alanlarını anlamadan çalıştırmak, niyeti bilinmeyen bir
        // isteği yönetici olarak yürütmek demektir.
        Assert.Null(ElevationRequest.TryParse(
            """{"version":99,"targetIds":["windows.temp"]}"""));
    }

    [Fact]
    public void Bos_hedef_listesi_reddedilir()
        => Assert.Null(ElevationRequest.TryParse("""{"version":1,"targetIds":[]}"""));

    [Theory]
    [InlineData(@"C:\Windows\System32")]
    [InlineData("../../../etc/passwd")]
    [InlineData("windows.temp; dism /online")]
    [InlineData("a|b")]
    [InlineData("a&b")]
    [InlineData("%SystemRoot%")]
    [InlineData("a\"b")]
    [InlineData("a\nb")]
    [InlineData("")]
    [InlineData("   ")]
    public void Yol_veya_kabuk_karakteri_tasiyan_id_istegi_tumden_reddeder(string id)
    {
        // ★ Hedef id'si bir yol DEĞİL; yolu yükseltilmiş süreç kendi kurallarından
        // çözer. Yol gibi görünen bir id niyeti belli eder: sessizce atlamak yerine
        // istek tümden reddedilir.
        var json = new ElevationRequest { TargetIds = [id] }.ToJson();

        Assert.Null(ElevationRequest.TryParse(json));
        Assert.False(ElevationRequest.IsAcceptableId(id));
    }

    [Fact]
    public void Bir_id_bozuksa_digerleri_de_calistirilmaz()
    {
        var json = new ElevationRequest { TargetIds = ["windows.temp", @"C:\Windows"] }.ToJson();

        // Kısmi kabul yok: güvenilmez bir mesajın kalanına da güvenilmez.
        Assert.Null(ElevationRequest.TryParse(json));
    }

    [Fact]
    public void Cok_uzun_id_reddedilir()
        => Assert.False(ElevationRequest.IsAcceptableId(new string('a', 129)));

    [Fact]
    public void Yanit_gidip_gelir()
    {
        var response = new ElevationResponse
        {
            Status = ElevationStatus.Completed,
            Results =
            [
                new ElevatedTargetResult
                {
                    TargetId = "windows.temp",
                    DisplayName = "Windows geçici klasörü (sistem)",
                    Outcome = CleanupOutcome.PartiallySucceeded,
                    FreedBytes = 123456,
                    DeletedFileCount = 10,
                    FailedFileCount = 2,
                    Detail = "2 dosya kilitli"
                }
            ]
        };

        var parsed = ElevationResponse.TryParse(response.ToJson());

        Assert.NotNull(parsed);
        Assert.Equal(ElevationStatus.Completed, parsed.Status);
        Assert.Equal(123456, parsed.TotalFreedBytes);

        var result = Assert.Single(parsed.Results);

        Assert.Equal(CleanupOutcome.PartiallySucceeded, result.Outcome);
        Assert.Equal("2 dosya kilitli", result.Detail);
    }

    [Fact]
    public void Bozuk_yanit_null_doner()
        => Assert.Null(ElevationResponse.TryParse("{bozuk"));

    [Fact]
    public void Kanal_adi_tahmin_edilemez_ve_dogrulanabilir()
    {
        var first = ElevationPipe.CreateName();
        var second = ElevationPipe.CreateName();

        Assert.NotEqual(first, second);
        Assert.True(ElevationPipe.IsValidName(first));
        Assert.StartsWith(ElevationPipe.NamePrefix, first, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("baska-kanal")]
    [InlineData("DevDiskCleaner.Elevation.")]
    [InlineData("DevDiskCleaner.Elevation.kisa")]
    [InlineData(@"DevDiskCleaner.Elevation.\..\pipe")]
    public void Beklenmeyen_kanal_adi_reddedilir(string? name)
        => Assert.False(ElevationPipe.IsValidName(name));

    [Fact]
    public async Task Kanal_mesaji_gidip_gelir()
    {
        using var stream = new MemoryStream();

        await ElevationPipe.WriteMessageAsync(stream, """{"a":1}""");

        stream.Position = 0;

        Assert.Equal("""{"a":1}""", await ElevationPipe.ReadMessageAsync(stream));
    }

    [Fact]
    public async Task Satir_sonu_gelmeyen_mesaj_kabul_edilmez()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("yarim mesaj"));

        // Yarım mesaj "boş istek" sayılır ve çağıran reddeder.
        Assert.Null(await ElevationPipe.ReadMessageAsync(stream));
    }

    [Fact]
    public async Task Sinirsiz_okuma_yok()
    {
        // ★ Karşı taraf satır sonu göndermeden sürekli yazarsa yükseltilmiş süreç
        // belleği tükenene kadar okumamalı.
        var payload = new string('a', ElevationPipe.MaxMessageBytes + 1024);

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(payload));

        Assert.Null(await ElevationPipe.ReadMessageAsync(stream));
    }

    [Fact]
    public async Task Sinirdan_uzun_mesaj_yazilmaz()
    {
        using var stream = new MemoryStream();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ElevationPipe.WriteMessageAsync(stream, new string('a', ElevationPipe.MaxMessageBytes)));
    }
}

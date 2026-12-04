using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevDiskCleaner.Tests.Packaging;

/// <summary>
/// Dağıtım dosyalarının tutarlılığı (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// Bu testler kod değil <b>yapılandırma</b> doğrular, ama hata bedeli yüksek: yanlış
/// sürüm numarası kullanıcının "hangi sürümü kurdum" sorusunu, yanlış kurulum kapsamı
/// ise plan §9'un "kapı başına onay" modelini bozar. İkisi de yalnızca dağıtımdan
/// sonra, kullanıcı makinesinde ortaya çıkar — o yüzden burada sabitlenir.
/// </para>
/// <para>
/// Depo kökü test ikilisinin konumundan yukarı doğru aranır; mutlak yol gömülmez.
/// </para>
/// </remarks>
public sealed class PackagingManifestTests
{
    private static string RepositoryRoot { get; } = FindRepositoryRoot();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DevDiskCleaner.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Depo kökü bulunamadı (DevDiskCleaner.sln yok).");
    }

    private static string ReadPackagingFile(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryRoot, .. parts]));

    private static string DeclaredVersion
    {
        get
        {
            var document = XDocument.Load(Path.Combine(RepositoryRoot, "Directory.Build.props"));

            var value = document
                .Descendants("DevDiskCleanerVersion")
                .Select(element => element.Value.Trim())
                .FirstOrDefault();

            Assert.False(
                string.IsNullOrWhiteSpace(value),
                "Directory.Build.props içinde DevDiskCleanerVersion yok.");

            return value!;
        }
    }

    private static string WingetVersionOf(string fileName)
    {
        var content = ReadPackagingFile("packaging", "winget", fileName);
        var match = Regex.Match(content, @"(?m)^PackageVersion:\s*(?<version>\S+)\s*$");

        Assert.True(match.Success, $"{fileName} içinde PackageVersion yok.");

        return match.Groups["version"].Value;
    }

    [Fact]
    public void SurumTekKaynaktanGelir_ProjeVeManifestAyrismaz()
    {
        // ★ Üç yerde elle tutulan sürüm kaçınılmaz olarak ayrışır; packaging/release.ps1
        // props'tan okuyup manifestlere yazar ve bu test onu sabitler.
        var version = DeclaredVersion;

        Assert.Equal(version, WingetVersionOf("DevDiskCleaner.DevDiskCleaner.yaml"));
        Assert.Equal(version, WingetVersionOf("DevDiskCleaner.DevDiskCleaner.installer.yaml"));
        Assert.Equal(version, WingetVersionOf("DevDiskCleaner.DevDiskCleaner.locale.tr-TR.yaml"));
    }

    [Fact]
    public void WingetKurulumu_PerUser_YoneticiYetkisiIstemez()
    {
        // ★ Plan §9: uygulama asInvoker başlar, yönetici yetkisi yalnızca yönetici
        // hedefleri için ve o anda istenir. perMachine kurulum "kurulumda zaten
        // yönetici oldum" algısı yaratıp kapı başına onay modelini zayıflatır.
        var installer = ReadPackagingFile("packaging", "winget", "DevDiskCleaner.DevDiskCleaner.installer.yaml");

        Assert.Matches(@"(?m)^Scope:\s*user\s*$", installer);
        Assert.DoesNotMatch(@"(?m)^\s*ElevationRequirement:\s*elevationRequired", installer);
    }

    [Fact]
    public void MsiKurulumu_PerUser()
    {
        var wxs = XDocument.Load(Path.Combine(RepositoryRoot, "packaging", "msi", "Product.wxs"));
        var package = wxs.Descendants().Single(element => element.Name.LocalName == "Package");

        Assert.Equal("perUser", package.Attribute("Scope")?.Value);
    }

    [Fact]
    public void MsiPaketi_YardimciSureciIcerir()
    {
        // ★ ElevatedProcessLauncher yardımcıyı AppContext.BaseDirectory içinde arar.
        // Pakete girmezse yönetici hedefleri çalışmaz; silme yapılmaz ama kullanıcı
        // nedenini bilmez.
        var wxs = ReadPackagingFile("packaging", "msi", "Product.wxs");

        Assert.Contains("DevDiskCleaner.App.exe", wxs, StringComparison.Ordinal);
        Assert.Contains("DevDiskCleaner.Elevated.exe", wxs, StringComparison.Ordinal);
    }

    [Fact]
    public void MsiKaldirmasi_KullaniciVerisiniSilmez()
    {
        // ★ Günlük (journal), kullanıcının "ne silindi" sorusunun tek cevabı.
        // Kaldırma sırasında onu yok etmek kabul edilemez; bu yüzden MSI'da
        // %APPDATA%/%LOCALAPPDATA% altındaki veri için RemoveFile/RemoveFolder yok.
        var wxs = ReadPackagingFile("packaging", "msi", "Product.wxs");

        Assert.DoesNotContain("<RemoveFile", wxs, StringComparison.Ordinal);
        Assert.DoesNotContain("util:RemoveFolderEx", wxs, StringComparison.Ordinal);

        // Tek izinli RemoveFolder, kurulumun kendi başlat menüsü klasörü.
        var removeFolders = Regex.Matches(wxs, "<RemoveFolder");
        Assert.Single(removeFolders);
        Assert.Contains("RemoveShortcutFolder", wxs, StringComparison.Ordinal);
    }

    [Fact]
    public void MsiVeWingetUrunKodu_Ayni()
    {
        // winget'in yükseltme/kaldırma takibi ProductCode'a dayanır; ayrışırsa
        // kullanıcı iki kopya kurulu görür.
        var wxs = XDocument.Load(Path.Combine(RepositoryRoot, "packaging", "msi", "Product.wxs"));
        var package = wxs.Descendants().Single(element => element.Name.LocalName == "Package");
        var productCode = package.Attribute("ProductCode")?.Value;

        Assert.False(string.IsNullOrWhiteSpace(productCode));

        var installer = ReadPackagingFile("packaging", "winget", "DevDiskCleaner.DevDiskCleaner.installer.yaml");

        Assert.Contains(productCode!, installer, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WingetAciklamasi_NeYapildiginiSoyler()
    {
        // ★ Kabul kriteri 8'in dağıtım tarafı: kullanıcı kurmadan önce ne olduğunu
        // bilmeli. "Diskinizi hızlandırın" türü bir metin neyin silindiğini gizler.
        var locale = ReadPackagingFile("packaging", "winget", "DevDiskCleaner.DevDiskCleaner.locale.tr-TR.yaml");

        Assert.Contains("onay", locale, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("günlü", locale, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ImzaAraci_OzelAnahtariDepoyaYazmaz()
    {
        // Araç özel anahtarı kullanıcı verdiği yola yazar; depo içine varsayılan
        // bir yol gömmemeli.
        var script = ReadPackagingFile("tools", "sign-rules.ps1");

        Assert.Contains("ExportParameters", script, StringComparison.Ordinal);
        Assert.Contains("depoya EKLEMEYİN", script, StringComparison.Ordinal);
        Assert.DoesNotContain("$PSScriptRoot\\ddc.pem", script, StringComparison.Ordinal);
    }

    [Fact]
    public void OzelAnahtarDosyalari_GitIgnoreIcinde()
    {
        // Özel anahtar sızarsa saldırgan kendi kural güncellemesini imzalayıp her
        // kurulumda istediği klasörü silinebilir hedef yapabilir.
        var ignore = ReadPackagingFile(".gitignore");

        Assert.Contains("*.pem", ignore, StringComparison.Ordinal);
    }

    [Fact]
    public void DepodaOzelAnahtarDosyasiYok()
    {
        var found = Directory
            .EnumerateFiles(RepositoryRoot, "*.pem", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(found);
    }
}

using System.Xml.Linq;

namespace DevDiskCleaner.Tests.Elevation;

/// <summary>
/// Manifest sözleşmesinin testleri (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// ★ Bu test <b>kaynak dosyaları</b> okur, derlenmiş ikiliyi değil: test paketi
/// yayın çıktısı olmadan da koşar. Yayın ikilisinde manifestin gerçekten gömülü
/// olduğu ayrıca <c>publish.ps1</c> sonrası elle doğrulanır.
/// </para>
/// <para>
/// ★ Burada korunan şey bir biçim değil bir <b>karar</b>: "kolaylık olsun" diye ana
/// uygulamanın manifestini <c>requireAdministrator</c>'a çevirmek, disk silen bir
/// uygulamayı her zaman yükseltilmiş çalıştırmak demek (plan §9). Bunu bir testin
/// yakalaması gerekir, bir kod incelemesinin hatırlamasına güvenilmez.
/// </para>
/// </remarks>
public sealed class ManifestTests
{
    private const string AsmV1 = "urn:schemas-microsoft-com:asm.v1";
    private const string AsmV3 = "urn:schemas-microsoft-com:asm.v3";

    [Fact]
    public void Ana_uygulama_asInvoker_olarak_baslar()
        => Assert.Equal("asInvoker", ExecutionLevel("DevDiskCleaner.App"));

    [Fact]
    public void Yalnizca_yardimci_surec_yonetici_ister()
        => Assert.Equal("requireAdministrator", ExecutionLevel("DevDiskCleaner.Elevated"));

    [Fact]
    public void Ana_uygulama_uzun_yol_destegi_ister()
    {
        // 260 karakter sınırı olmadan derin önbellek ağaçları (Gradle, node_modules)
        // taranamaz; tarayıcı bunu zaten \\?\ ile çözüyor ama manifest de açık olmalı.
        var manifest = Load("DevDiskCleaner.App");

        var longPath = manifest.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "longPathAware");

        Assert.NotNull(longPath);
        Assert.Equal("true", longPath.Value);
    }

    private static string ExecutionLevel(string project)
    {
        var level = Load(project)
            .Element(XName.Get("trustInfo", "urn:schemas-microsoft-com:asm.v2"))
            ?.Element(XName.Get("security", "urn:schemas-microsoft-com:asm.v2"))
            ?.Element(XName.Get("requestedPrivileges", AsmV3))
            ?.Element(XName.Get("requestedExecutionLevel", AsmV3))
            ?.Attribute("level")
            ?.Value;

        Assert.NotNull(level);

        return level;
    }

    private static XElement Load(string project)
    {
        var path = Path.Combine(RepositoryRoot(), project, "app.manifest");

        Assert.True(File.Exists(path), $"Manifest bulunamadı: {path}");

        var root = XDocument.Load(path).Root;

        Assert.NotNull(root);
        Assert.Equal(XName.Get("assembly", AsmV1), root.Name);

        return root;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DevDiskCleaner.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);

        return directory.FullName;
    }
}

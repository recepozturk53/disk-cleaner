namespace DevDiskCleaner.Tests.Infrastructure;

/// <summary>
/// Yalnızca Windows'ta anlamlı olan testi işaretler; başka platformda atlanır.
/// </summary>
/// <remarks>
/// Uygulama Windows'a özgü (adlandırılmış kanal semantiği, UAC, Restart Manager),
/// ama test paketinin başka bir platformda <b>yanlış kırmızı</b> vermesi yerine
/// atlaması doğru: atlanan test "çalıştırılmadı" der, başarısız test "bozuk" der.
/// </remarks>
public sealed class WindowsOnlyFactAttribute : FactAttribute
{
    /// <summary>Windows dışında atlama gerekçesini ayarlar.</summary>
    public WindowsOnlyFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Yalnızca Windows'ta çalışır.";
        }
    }
}

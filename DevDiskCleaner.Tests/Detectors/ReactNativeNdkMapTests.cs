using DevDiskCleaner.Core.Detectors;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Plan §5: eşleme tablosu projenin gerçek gereksinimini verir; "en yeni NDK"
/// tahmini yapılmaz.
/// </summary>
public sealed class ReactNativeNdkMapTests
{
    [Fact]
    public void SessionCaseResolvesToTheVersionThatWasActuallyNeeded()
    {
        // ★ Oturumda RN 0.83 / Expo 55 → NDK 27.1.12297006 gerekiyordu.
        Assert.Equal("27.1.12297006", ReactNativeNdkMap.ResolveNdkVersion("0.83.1"));
    }

    [Theory]
    [InlineData("0.76.0", "27.1.12297006")]
    [InlineData("0.74.5", "26.1.10909125")]
    [InlineData("0.72.6", "23.1.7779620")]
    public void KnownVersionsResolveExactly(string reactNative, string expected)
    {
        Assert.Equal(expected, ReactNativeNdkMap.ResolveNdkVersion(reactNative));
    }

    [Fact]
    public void NewerThanTheTableFallsBackToTheLastKnownEntry()
    {
        // Tabloda olmayan yeni bir sürüm, bilinen son sürümün NDK'sını korumaya
        // devam eder: tahmin yukarı doğru yapılmaz, bu yüzden fazladan bir sürüm
        // korunur — fazladan bir sürüm silinmez.
        Assert.Equal("27.1.12297006", ReactNativeNdkMap.ResolveNdkVersion("0.95.0"));
    }

    [Theory]
    [InlineData("0.60.0")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("latest")]
    [InlineData("0")]
    public void UnresolvableVersionsReturnNull(string? reactNative)
    {
        // null → çağıran "gereksinim türetilemedi" sayar ve hiçbir sürüm silinmez.
        Assert.Null(ReactNativeNdkMap.ResolveNdkVersion(reactNative));
    }

    [Theory]
    [InlineData("^0.83.0")]
    [InlineData("~0.83.0")]
    [InlineData("v0.83.0")]
    public void SemverPrefixesAreIgnored(string reactNative)
    {
        Assert.Equal("27.1.12297006", ReactNativeNdkMap.ResolveNdkVersion(reactNative));
    }

    [Fact]
    public void EmbeddedTableIsActuallyLoaded()
    {
        // Gömülü kaynak kaybolursa tablo sessizce boşalır ve hiçbir NDK sürümü
        // "kullanılıyor" sayılmaz. Bu güvenli ama işe yaramaz hâli testle yakalıyoruz.
        Assert.NotEmpty(ReactNativeNdkMap.All);
        Assert.All(ReactNativeNdkMap.All, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.ReactNative));
            Assert.False(string.IsNullOrWhiteSpace(entry.Ndk));
        });
    }
}

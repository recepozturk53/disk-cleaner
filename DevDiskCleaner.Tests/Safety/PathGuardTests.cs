using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Safety;

/// <summary>
/// Plan §3 ve §13/1: bu testler koddan önce yazıldı ve pazarlık konusu değil.
/// Kötü yol vakalarının hepsi <see cref="UnsafePathException"/> fırlatmalı.
/// </summary>
public sealed class PathGuardTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly PathGuard _guard;
    private readonly string _targetRoot;

    public PathGuardTests()
    {
        // Allow-list testin geçici ağacıyla sınırlı — gerçek sistem yolu asla kapsamda değil.
        _targetRoot = _temp.CreateDirectory("cache-target");
        _guard = new PathGuard(new RuleScope([_targetRoot]));
    }

    public void Dispose() => _temp.Dispose();

    // ---- Kapsamda olan yollar geçmeli -------------------------------------

    [Fact]
    public void AllowsTargetRootItself()
    {
        _guard.AssertDeletable(_targetRoot);
    }

    [Fact]
    public void AllowsFileWithinTarget()
    {
        var file = _temp.CreateFile(Path.Combine("cache-target", "sub", "a.bin"), 16);

        _guard.AssertDeletable(file);
    }

    [Fact]
    public void AllowsTrailingSeparatorWithinTarget()
    {
        var directory = _temp.CreateDirectory("cache-target", "sub");

        _guard.AssertDeletable(directory + Path.DirectorySeparatorChar);
    }

    // ---- Boş / bozuk girdi ------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void RejectsBlankPath(string path)
    {
        AssertRejected(path);
    }

    [Fact]
    public void RejectsNullPath()
    {
        Assert.Throws<ArgumentNullException>(() => _guard.AssertDeletable(null!));
    }

    // ---- Kökler ve korunan sistem klasörleri ------------------------------

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:")]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)")]
    [InlineData(@"C:\ProgramData")]
    [InlineData(@"C:\Users")]
    [InlineData(@"c:\windows")]
    public void RejectsRootsAndProtectedDirectories(string path)
    {
        AssertRejected(path);
    }

    [Fact]
    public void RejectsUserProfileItself()
    {
        AssertRejected(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.MyDocuments)]
    [InlineData(Environment.SpecialFolder.Desktop)]
    [InlineData(Environment.SpecialFolder.MyPictures)]
    [InlineData(Environment.SpecialFolder.MyVideos)]
    [InlineData(Environment.SpecialFolder.MyMusic)]
    public void RejectsPersonalFolders(Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder);

        // Boş dönebilen klasörler için test anlamsız olur; atla.
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        AssertRejected(path);
    }

    [Fact]
    public void RejectsPathShorterThanMinimumLength()
    {
        AssertRejected(@"C:\a");
    }

    [Theory]
    [InlineData(@"C:\Windows", "korunan sistem klasörü")]
    [InlineData(@"C:\Users", "korunan sistem klasörü")]
    [InlineData(@"C:\", "sürücü kökü")]
    [InlineData(@"\\server\share\x", "UNC veya cihaz yolu")]
    [InlineData(@"C:\PROGRA~1\x", "8.3 kısa ad içeriyor")]
    [InlineData("cache-target", "tam yol değil (göreli yol)")]
    public void ReportsSpecificReason(string path, string expectedReason)
    {
        // Gerekçe kullanıcıya gösterilen metin: "C:\Windows" için "yol köke çok yakın"
        // demek yanlış ve kafa karıştırıcı olur.
        var exception = Assert.Throws<UnsafePathException>(() => _guard.AssertDeletable(path));

        Assert.Equal(expectedReason, exception.Reason);
    }

    // ---- Kural kapsamı dışındaki yollar ----------------------------------

    [Fact]
    public void RejectsPathOutsideAnyKnownTarget()
    {
        var outside = _temp.CreateDirectory("not-a-target");

        AssertRejected(outside);
    }

    [Fact]
    public void RejectsSiblingWithTargetNameAsPrefix()
    {
        // "cache-target-backup", "cache-target" ile başlıyor ama onun altında DEĞİL.
        var sibling = _temp.CreateDirectory("cache-target-backup");

        AssertRejected(sibling);
    }

    [Fact]
    public void RejectsParentOfTarget()
    {
        AssertRejected(_temp.Root);
    }

    // ---- Göreli yol / normalleştirme kaçışları ---------------------------

    [Fact]
    public void RejectsDotDotEscapingTarget()
    {
        var escaping = Path.Combine(_targetRoot, "..", "not-a-target");

        AssertRejected(escaping);
    }

    [Fact]
    public void RejectsDotDotLandingOnProtectedDirectory()
    {
        AssertRejected(@"C:\Windows\System32\..");
    }

    [Fact]
    public void RejectsRelativePath()
    {
        AssertRejected("cache-target");
    }

    // ---- UNC / cihaz yolları / 8.3 kısa ad -------------------------------

    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\server\share\folder")]
    [InlineData(@"\\?\UNC\server\share\folder")]
    [InlineData(@"\\.\PhysicalDrive0")]
    public void RejectsUncAndDevicePaths(string path)
    {
        AssertRejected(path);
    }

    [Fact]
    public void RejectsShortNamePath()
    {
        AssertRejected(@"C:\PROGRA~1\something");
    }

    [Fact]
    public void RejectsShortNameEvenWithinTargetPrefix()
    {
        AssertRejected(Path.Combine(_targetRoot, "LONGNA~1"));
    }

    // ---- Reparse point ---------------------------------------------------

    [Fact]
    public void RejectsJunctionInsideTarget()
    {
        var realDirectory = _temp.CreateDirectory("cache-target", "real");
        if (!_temp.TryCreateJunction(Path.Combine("cache-target", "link"), realDirectory))
        {
            return; // junction kurulamadı (yetki yok) → test atlanır
        }

        AssertRejected(Path.Combine(_targetRoot, "link"));
    }

    // ---- Var olmayan yol -------------------------------------------------

    [Fact]
    public void AllowsMissingPathWithinTarget()
    {
        // Yürütme sırasında hedef silinmiş olabilir; guard bunu "güvensiz" saymaz,
        // yokluğu yürütücü ele alır.
        _guard.AssertDeletable(Path.Combine(_targetRoot, "yok-boyle-bir-sey"));
    }

    // ---- Yardımcılar -----------------------------------------------------

    private void AssertRejected(string path)
    {
        var exception = Assert.Throws<UnsafePathException>(() => _guard.AssertDeletable(path));

        Assert.Equal(path, exception.Path);
        Assert.False(string.IsNullOrWhiteSpace(exception.Reason));
    }
}

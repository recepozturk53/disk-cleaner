using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>
/// Silen kodun testleri. ★ Hiçbir test gerçek sistem yolunu kapsama almaz:
/// guard'ın allow-list'i her zaman geçici test ağacıdır (plan §10).
/// </summary>
public sealed class FileSystemExecutorTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    private FileSystemExecutor CreateExecutor(params string[] roots)
        => new(new PathGuard(new RuleScope(roots.Length == 0 ? [_temp.Root] : roots)),
            new Win32DiskUsageReader());

    [Fact]
    public void ClearDirectoryContents_kapsam_disindaki_yolu_reddeder()
    {
        var outside = _temp.CreateDirectory("outside", "cache");
        _temp.CreateFile(Path.Combine("outside", "cache", "a.bin"), 16);

        // Kapsam yalnızca "inside" altını kapsıyor; "outside" içinde olsa bile
        // kural kapsamında değil.
        var executor = CreateExecutor(_temp.CreateDirectory("inside"));

        var exception = Assert.Throws<UnsafePathException>(() => executor.ClearDirectoryContents(outside));

        Assert.Equal("hiçbir kuralın kapsamında değil", exception.Reason);
        Assert.True(File.Exists(Path.Combine(outside, "a.bin")));
    }

    [Fact]
    public void ClearDirectoryContents_korunan_kisisel_klasoru_reddeder()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        // Kapsam bilerek Belgeler'i içerecek şekilde kurulsa bile guard reddeder:
        // korunan klasör listesi kapsamdan önce gelir.
        var executor = CreateExecutor(documents);

        var exception = Assert.Throws<UnsafePathException>(() => executor.ClearDirectoryContents(documents));

        Assert.Equal("korunan sistem klasörü", exception.Reason);
    }

    [Fact]
    public void ClearDirectoryContents_icerigi_siler_klasoru_birakir()
    {
        var cache = _temp.CreateDirectory("cache");
        _temp.CreateFile(Path.Combine("cache", "a.bin"), 1024);
        _temp.CreateFile(Path.Combine("cache", "nested", "b.bin"), 2048);

        var tally = CreateExecutor().ClearDirectoryContents(cache);

        // Plan §8: araçlar klasörün varlığına güvenir, klasör kalmalı.
        Assert.True(Directory.Exists(cache));
        Assert.Empty(Directory.GetFileSystemEntries(cache));
        Assert.Equal(2, tally.DeletedFiles);
        Assert.Equal(0, tally.FailedFiles);
        Assert.True(tally.FreedBytes >= 3072);
    }

    [Fact]
    public void DeleteDirectory_klasorun_kendisini_de_siler()
    {
        var target = _temp.CreateDirectory("tool", "old-version");
        _temp.CreateFile(Path.Combine("tool", "old-version", "a.bin"), 512);

        var tally = CreateExecutor().DeleteDirectory(target);

        Assert.False(Directory.Exists(target));
        Assert.Equal(1, tally.DeletedFiles);
        Assert.Equal(0, tally.FailedFiles);
    }

    [Fact]
    public void ClearDirectoryContents_var_olmayan_yolda_hata_vermez()
    {
        var missing = _temp.Combine("never-created");

        var tally = CreateExecutor().ClearDirectoryContents(missing);

        // Hedef tarama ile yürütme arasında silinmiş olabilir; bu bir hata değil.
        Assert.True(tally.IsEmpty);
        Assert.Equal(CleanupOutcome.Succeeded, tally.ToOutcome());
    }

    [Fact]
    public void ClearDirectoryContents_kilitli_dosyada_kismi_basari_dondurur()
    {
        var cache = _temp.CreateDirectory("cache");
        var free = _temp.CreateFile(Path.Combine("cache", "free.bin"), 1024);
        var locked = _temp.CreateFile(Path.Combine("cache", "locked.bin"), 1024);

        using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        var tally = CreateExecutor().ClearDirectoryContents(cache);

        // Kilitli tek dosya hedefin tamamını düşürmez (plan §8 adım 3).
        Assert.False(File.Exists(free));
        Assert.True(File.Exists(locked));
        Assert.Equal(1, tally.DeletedFiles);
        Assert.Equal(1, tally.FailedFiles);
        Assert.Equal(CleanupOutcome.PartiallySucceeded, tally.ToOutcome());
        Assert.NotNull(tally.FirstError);
    }

    [Fact]
    public void ClearDirectoryContents_salt_okunur_dosyayi_siler()
    {
        var cache = _temp.CreateDirectory("cache");
        var file = _temp.CreateFile(Path.Combine("cache", "ro.bin"), 256);
        File.SetAttributes(file, FileAttributes.ReadOnly);

        var tally = CreateExecutor().ClearDirectoryContents(cache);

        Assert.False(File.Exists(file));
        Assert.Equal(1, tally.DeletedFiles);
    }

    [Fact]
    public void ClearDirectoryContents_junctionu_izlemez_ve_silmez()
    {
        var outside = _temp.CreateDirectory("outside");
        var victim = _temp.CreateFile(Path.Combine("outside", "precious.bin"), 1024);
        var cache = _temp.CreateDirectory("cache");

        if (!_temp.TryCreateJunction(Path.Combine("cache", "link"), outside))
        {
            // CI'da junction kurma yetkisi olmayabilir.
            return;
        }

        var tally = CreateExecutor().ClearDirectoryContents(cache);

        // ★ Junction izlenmez: bağlantının ucundaki dosya hayatta kalır.
        Assert.True(File.Exists(victim));
        Assert.True(Directory.Exists(Path.Combine(cache, "link")));
        Assert.Equal(1, tally.FailedFiles);
        Assert.Contains("reparse point", tally.FirstError, StringComparison.Ordinal);
    }

    [Fact]
    public void DeleteFiles_kapsam_disindaki_dosyayi_atlar_digerlerini_siler()
    {
        var inside = _temp.CreateDirectory("inside");
        var allowed = _temp.CreateFile(Path.Combine("inside", "a.bin"), 128);
        var outside = _temp.CreateFile(Path.Combine("outside", "b.bin"), 128);

        var tally = CreateExecutor(inside).DeleteFiles([allowed, outside]);

        Assert.False(File.Exists(allowed));
        Assert.True(File.Exists(outside));
        Assert.Equal(1, tally.DeletedFiles);
        Assert.Equal(1, tally.FailedFiles);
        Assert.Contains("hiçbir kuralın kapsamında değil", tally.FirstError, StringComparison.Ordinal);
    }

    [Fact]
    public void DeleteVersionsExcept_korunacak_kume_bossa_hicbir_seyi_silmez()
    {
        var root = _temp.CreateDirectory("ndk");
        _temp.CreateFile(Path.Combine("ndk", "27.1", "a.bin"), 64);
        _temp.CreateFile(Path.Combine("ndk", "28.2", "b.bin"), 64);

        var tally = CreateExecutor().DeleteVersionsExcept(root, new HashSet<string>());

        // Boş küme "hepsini sil" değil "bilmiyorum" demek: yanlış sürümü silmek
        // build'i kırar (plan §5).
        Assert.True(Directory.Exists(Path.Combine(root, "27.1")));
        Assert.True(Directory.Exists(Path.Combine(root, "28.2")));
        Assert.Equal(0, tally.DeletedFiles);
        Assert.Equal(CleanupOutcome.Failed, tally.ToOutcome());
    }

    [Fact]
    public void DeleteVersionsExcept_kullanilan_surumu_korur()
    {
        var root = _temp.CreateDirectory("ndk");
        _temp.CreateFile(Path.Combine("ndk", "27.1", "a.bin"), 64);
        _temp.CreateFile(Path.Combine("ndk", "28.2", "b.bin"), 64);

        var tally = CreateExecutor().DeleteVersionsExcept(root, new HashSet<string> { "27.1" });

        Assert.True(Directory.Exists(Path.Combine(root, "27.1")));
        Assert.False(Directory.Exists(Path.Combine(root, "28.2")));
        Assert.Equal(1, tally.DeletedFiles);
    }

    [Fact]
    public void DeleteVersionsExcept_kapsam_disi_koku_reddeder()
    {
        var root = _temp.CreateDirectory("ndk");
        var executor = CreateExecutor(_temp.CreateDirectory("other"));

        Assert.Throws<UnsafePathException>(
            () => executor.DeleteVersionsExcept(root, new HashSet<string> { "27.1" }));
    }

    [Fact]
    public void ClearDirectoryContents_iptal_edilebilir()
    {
        var cache = _temp.CreateDirectory("cache");

        for (var index = 0; index < 50; index++)
        {
            _temp.CreateFile(Path.Combine("cache", $"f{index}.bin"), 16);
        }

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => CreateExecutor().ClearDirectoryContents(cache, cancellation.Token));
    }

    [Fact]
    public void ClearDirectoryContents_uzun_yoldaki_dosyayi_siler()
    {
        var segment = new string('u', 60);
        var relative = Path.Combine("cache", segment, segment, segment, segment, "deep.bin");

        _temp.CreateFile(relative, 128);
        var cache = _temp.Combine("cache");

        var tally = CreateExecutor().ClearDirectoryContents(cache);

        // 260 karakter sınırını aşan yol sessizce atlanırsa kullanıcıya teslim
        // edilmeyen kazanç raporlanır (plan §4).
        Assert.Equal(1, tally.DeletedFiles);
        Assert.Equal(0, tally.FailedFiles);
    }

    public void Dispose() => _temp.Dispose();
}

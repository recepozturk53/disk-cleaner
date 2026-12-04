using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Dosya ve klasör silen tek bileşen (plan §1, §8).
/// </summary>
/// <remarks>
/// ★ Pazarlıksız kural: <b>her</b> silme <see cref="PathGuard.AssertDeletable"/>'dan
/// geçer. Guard yalnızca hedefin köküne değil, silinen her dosya ve alt klasöre
/// uygulanır: kapsamdaki bir klasörün içinden dışarı çıkan bir junction veya
/// sonradan oluşmuş bir bağlantı tek dosya düzeyinde yakalanır.
/// <para>
/// Diğer plan kuralları:
/// <list type="bullet">
/// <item>Önbellek hedeflerinde klasörün <b>içi</b> boşaltılır, klasör bırakılır —
/// bazı araçlar klasörün varlığına güvenir (plan §8).</item>
/// <item>Reparse point izlenmez; junction'ın kendisi silinmez, içine girilmez.</item>
/// <item>Kilitli veya erişilemeyen tek dosya tüm hedefi düşürmez; sayılır ve sonuç
/// <see cref="CleanupOutcome.PartiallySucceeded"/> olur.</item>
/// <item>Boyut silmeden <b>hemen önce</b> ölçülür: silinen dosyanın boyutu sonradan
/// okunamaz, tahmin de raporlanmaz.</item>
/// </list>
/// </para>
/// </remarks>
public sealed class FileSystemExecutor
{
    private readonly PathGuard _guard;
    private readonly IDiskUsageReader _usageReader;

    /// <param name="guard">★ Silme izni veren guard. Null olamaz.</param>
    /// <param name="usageReader">
    /// Fiziksel boyut okuyucu. Kazanç <c>FileInfo.Length</c> ile değil fiziksel
    /// boyutla raporlanır (plan §2).
    /// </param>
    public FileSystemExecutor(PathGuard guard, IDiskUsageReader usageReader)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(usageReader);

        _guard = guard;
        _usageReader = usageReader;
    }

    /// <summary>
    /// Klasörün <b>içini</b> boşaltır, klasörün kendisini bırakır.
    /// </summary>
    /// <param name="directory">Boşaltılacak klasör.</param>
    /// <param name="ct">İptal belirteci.</param>
    /// <exception cref="UnsafePathException">
    /// Guard klasörü reddetti. Hiçbir şey silinmemiştir.
    /// </exception>
    public DeletionTally ClearDirectoryContents(string directory, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var tally = new DeletionTally();

        // ★ Kök kontrolü silmeden önce, tek seferde. Reddedilirse istisna çağırana
        // gider: hedef atlanır, sessizce "0 bayt silindi" denmez.
        _guard.AssertDeletable(directory);

        if (!Directory.Exists(LongPath.Prefix(directory)))
        {
            return tally;
        }

        DeleteChildren(directory, tally, ct);
        return tally;
    }

    /// <summary>
    /// Klasörü içeriğiyle birlikte siler. Önce içi boşaltılır, sonra klasörün
    /// kendisi silinir; böylece kısmi başarıda ne silindiği bilinir.
    /// </summary>
    /// <param name="directory">Silinecek klasör.</param>
    /// <param name="ct">İptal belirteci.</param>
    /// <exception cref="UnsafePathException">Guard klasörü reddetti.</exception>
    public DeletionTally DeleteDirectory(string directory, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var tally = ClearDirectoryContents(directory, ct);

        if (tally.FailedFiles > 0)
        {
            // İçi tam boşalmadıysa klasörü silmeyi denemek anlamsız; hata mesajı da
            // gerçek sebebi (kilitli dosya) gizler.
            return tally;
        }

        TryRemoveDirectory(directory, tally);
        return tally;
    }

    /// <summary>
    /// Tek tek dosyaları siler. Bir dosya reddedilirse yalnızca o dosya atlanır;
    /// diğerleri silinir ve ret sebebi sayaçlara yazılır.
    /// </summary>
    /// <param name="paths">Silinecek dosyalar.</param>
    /// <param name="ct">İptal belirteci.</param>
    public DeletionTally DeleteFiles(IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var tally = new DeletionTally();

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            // ★ Her dosya tek tek guard'dan geçer.
            if (!_guard.IsDeletable(path, out var reason))
            {
                tally.RecordFailed($"{path}: {reason}");
                continue;
            }

            if (!File.Exists(LongPath.Prefix(path)))
            {
                continue;
            }

            TryDeleteFile(path, tally);
        }

        return tally;
    }

    /// <summary>
    /// Kök altındaki alt klasörlerden <paramref name="keep"/> dışındakileri siler
    /// (plan §2 <c>KeepVersions</c>). Korunacak küme boşsa <b>hiçbir şey silinmez</b>:
    /// boş küme "hepsini sil" anlamına gelmez, "hangisinin kullanıldığını bilmiyorum"
    /// anlamına gelir ve yanlış sürümü silmek build'i kırar.
    /// </summary>
    /// <param name="rootPath">Sürümlerin bulunduğu kök.</param>
    /// <param name="keep">Korunacak alt klasör adları.</param>
    /// <param name="ct">İptal belirteci.</param>
    /// <exception cref="UnsafePathException">Guard kökü reddetti.</exception>
    public DeletionTally DeleteVersionsExcept(
        string rootPath,
        IReadOnlySet<string> keep,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        ArgumentNullException.ThrowIfNull(keep);

        var tally = new DeletionTally();

        _guard.AssertDeletable(rootPath);

        if (keep.Count == 0)
        {
            tally.RecordFailed(
                "korunacak sürüm kümesi boş — hangi sürümün kullanıldığı bilinmiyor, "
                + "hiçbir sürüm silinmedi");
            return tally;
        }

        var prefixed = LongPath.Prefix(rootPath);

        if (!Directory.Exists(prefixed))
        {
            return tally;
        }

        foreach (var directory in EnumerateChildDirectories(prefixed, tally))
        {
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileName(directory);

            if (keep.Contains(name))
            {
                continue;
            }

            var visible = LongPath.Strip(directory);

            if (!_guard.IsDeletable(visible, out var reason))
            {
                tally.RecordFailed($"{visible}: {reason}");
                continue;
            }

            DeleteChildren(visible, tally, ct);
            TryRemoveDirectory(visible, tally);
        }

        return tally;
    }

    private void DeleteChildren(string directory, DeletionTally tally, CancellationToken ct)
    {
        var prefixed = LongPath.Prefix(directory);

        foreach (var file in EnumerateChildFiles(prefixed, tally))
        {
            ct.ThrowIfCancellationRequested();

            var visible = LongPath.Strip(file);

            // ★ Alt dosyalar da guard'dan geçer: kapsam dışına çıkan bir yol veya
            // sonradan oluşmuş bir bağlantı burada yakalanır.
            if (!_guard.IsDeletable(visible, out var reason))
            {
                tally.RecordFailed($"{visible}: {reason}");
                continue;
            }

            TryDeleteFile(visible, tally);
        }

        foreach (var child in EnumerateChildDirectories(prefixed, tally))
        {
            ct.ThrowIfCancellationRequested();

            var visible = LongPath.Strip(child);

            if (IsReparsePoint(child))
            {
                // Junction İZLENMEZ ve silinmez: içine girmek kapsam dışına çıkarır,
                // kendisini silmek kullanıcının kurduğu bağlantıyı bozar.
                tally.RecordFailed($"{visible}: reparse point (junction/symlink) — izlenmedi");
                continue;
            }

            if (!_guard.IsDeletable(visible, out var reason))
            {
                tally.RecordFailed($"{visible}: {reason}");
                continue;
            }

            DeleteChildren(visible, tally, ct);
            TryRemoveDirectory(visible, tally);
        }
    }

    private void TryDeleteFile(string path, DeletionTally tally)
    {
        long allocated;

        try
        {
            // Boyut silmeden ÖNCE ölçülür; silindikten sonra okunamaz.
            allocated = _usageReader.Measure(new FileInfo(LongPath.Prefix(path))).AllocatedBytes;
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            allocated = 0;
        }

        try
        {
            var prefixed = LongPath.Prefix(path);

            // Salt okunur bayrağı silmeyi engeller; önbelleklerde sık görülür.
            var attributes = File.GetAttributes(prefixed);

            if (attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(prefixed, attributes & ~FileAttributes.ReadOnly);
            }

            File.Delete(prefixed);
            tally.RecordDeleted(allocated);
        }
        catch (FileNotFoundException)
        {
            // Başka bir süreç silmiş; hata değil.
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            // Kilitli dosya hedefin tamamını düşürmez (plan §8 adım 3).
            tally.RecordFailed($"{path}: {exception.Message}");
        }
    }

    private static void TryRemoveDirectory(string directory, DeletionTally tally)
    {
        try
        {
            Directory.Delete(LongPath.Prefix(directory), recursive: false);
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            tally.RecordFailed($"{directory}: {exception.Message}");
        }
    }

    private static IEnumerable<string> EnumerateChildFiles(string prefixedDirectory, DeletionTally tally)
    {
        try
        {
            return Directory.EnumerateFiles(prefixedDirectory, "*", CreateEnumerationOptions()).ToArray();
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            tally.RecordFailed($"{LongPath.Strip(prefixedDirectory)}: {exception.Message}");
            return [];
        }
    }

    private static IEnumerable<string> EnumerateChildDirectories(string prefixedDirectory, DeletionTally tally)
    {
        try
        {
            // Reparse point'ler burada ELENMEZ: junction'ı görmemiz gerekiyor ki
            // izlemeden atladığımızı kullanıcıya bildirelim (Faz 2'de sayaç hep 0
            // kalmasının sebebi buydu).
            return Directory.EnumerateDirectories(prefixedDirectory, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false
            }).ToArray();
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            tally.RecordFailed($"{LongPath.Strip(prefixedDirectory)}: {exception.Message}");
            return [];
        }
    }

    private static EnumerationOptions CreateEnumerationOptions() => new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    private static bool IsReparsePoint(string prefixedPath)
    {
        try
        {
            return File.GetAttributes(prefixedPath).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            // Okunamayan yolu junction saymak güvenli taraftır: izlemeyiz.
            return true;
        }
    }

    private static bool IsRecoverable(Exception exception) => exception
        is IOException
        or UnauthorizedAccessException
        or ArgumentException
        or NotSupportedException
        or System.Security.SecurityException;
}

using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Tek bir klasörün diskte kapladığı yeri ölçer; detector'lar alt öğe boyutlarını
/// bununla doldurur.
/// </summary>
/// <remarks>
/// ★ Her zaman <see cref="FileSize.AllocatedBytes"/> toplanır, <c>FileInfo.Length</c>
/// değil (plan §2): sparse dosya mantıksal boyutuyla 512 GB görünebilir ama diskte
/// 1,8 GB yer kaplar. Ölçüm başarısız olursa <c>null</c> döner — <c>0</c> ile
/// karıştırılmaz.
/// </remarks>
public static class DirectorySizeProbe
{
    /// <summary>
    /// Klasörün (alt klasörleriyle) fiziksel boyutunu ölçer; ölçülemezse <c>null</c>.
    /// </summary>
    /// <param name="path">Ölçülecek klasör.</param>
    /// <param name="ct">İptal belirteci.</param>
    public static long? TryMeasure(string? path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var prefixed = LongPath.Prefix(path);

        if (!Directory.Exists(prefixed))
        {
            return null;
        }

        var reader = new Win32DiskUsageReader();
        long total = 0;

        try
        {
            foreach (var file in new DirectoryInfo(prefixed).EnumerateFiles("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                // Junction/symlink izlenmez (plan §3): bağlantının ucundaki veri bu
                // öğenin boyutu sayılmaz.
                AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                ct.ThrowIfCancellationRequested();
                total += reader.Measure(file).AllocatedBytes;
            }

            return total;
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or ArgumentException)
        {
            return null;
        }
    }
}

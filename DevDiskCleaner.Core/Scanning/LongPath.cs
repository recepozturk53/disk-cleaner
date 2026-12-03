namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Uzun yol (260 karakter üstü) desteği. Plan §4: iç içe <c>node_modules</c>
/// yapıları sınırı aşar; aşan dosyalar sessizce atlanırsa raporlanan boyut yanlış çıkar.
/// </summary>
public static class LongPath
{
    private const string DevicePrefix = @"\\?\";
    private const string UncDevicePrefix = @"\\?\UNC\";

    /// <summary>
    /// Yola gerektiğinde <c>\\?\</c> önekini ekler. Zaten önekli, göreli veya
    /// Windows dışı yollara dokunmaz.
    /// </summary>
    public static string Prefix(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!OperatingSystem.IsWindows())
        {
            return path;
        }

        if (path.StartsWith(DevicePrefix, StringComparison.Ordinal)
            || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return path;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return path;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return UncDevicePrefix + path[2..];
        }

        return DevicePrefix + path;
    }

    /// <summary>Varsa <c>\\?\</c> önekini kaldırır; kullanıcıya gösterilen yol için.</summary>
    public static string Strip(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (path.StartsWith(UncDevicePrefix, StringComparison.Ordinal))
        {
            return @"\\" + path[UncDevicePrefix.Length..];
        }

        return path.StartsWith(DevicePrefix, StringComparison.Ordinal)
            ? path[DevicePrefix.Length..]
            : path;
    }
}

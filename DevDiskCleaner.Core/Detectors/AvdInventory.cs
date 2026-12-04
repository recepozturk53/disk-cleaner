namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// <c>%USERPROFILE%\.android\avd</c> altındaki emülatörleri ve kullandıkları
/// system-image'ları okur (plan §5).
/// </summary>
/// <remarks>
/// <para>
/// Her AVD'nin <c>config.ini</c> dosyasındaki <c>image.sysdir.1</c> satırı hangi
/// imajın kullanıldığını söyler:
/// </para>
/// <code>image.sysdir.1 = system-images\android-36\google_apis\x86_64\</code>
/// <para>
/// Hiçbir AVD'nin referans vermediği imaj silinebilir. ★ <c>google_apis</c> ≠
/// <c>google_apis_playstore</c> — varyant adı <b>tam</b> eşleştirilir, yoksa
/// kullanımda olan bir imaj silinebilir.
/// </para>
/// <para>
/// ★ Snapshot kuralı: <c>snapshots\default_boot</c> silinebilir (emülatör cold boot
/// yapar, veri kalır). <c>userdata-qemu.img.qcow2</c> <b>asla</b> — o kullanıcının
/// emülatör içindeki verisi. Oturumda 3,59 GB'lık bu dosya korundu, 2,01 GB
/// snapshot silindi.
/// </para>
/// </remarks>
public sealed class AvdInventory
{
    /// <summary>
    /// Silinmesi hiçbir koşulda önerilmeyen AVD dosyaları: emülatör içindeki
    /// kullanıcı verisi.
    /// </summary>
    public static IReadOnlySet<string> ProtectedAvdFiles { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "userdata-qemu.img",
            "userdata-qemu.img.qcow2",
            "userdata.img",
            "userdata.img.qcow2",
            "sdcard.img",
            "sdcard.img.qcow2"
        };

    /// <summary>
    /// AVD klasörünü okur; klasör yoksa boş liste döner.
    /// </summary>
    /// <param name="avdRoot"><c>%USERPROFILE%\.android\avd</c>.</param>
    /// <param name="ct">İptal belirteci.</param>
    public IReadOnlyList<AvdEntry> ReadAvds(string avdRoot, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(avdRoot);

        if (!Directory.Exists(avdRoot))
        {
            return [];
        }

        var entries = new List<AvdEntry>();

        foreach (var iniFile in SafeEnumerateFiles(avdRoot, "*.ini"))
        {
            ct.ThrowIfCancellationRequested();

            // <ad>.ini dosyası <ad>.avd klasörünü işaret eder; klasör adı kaynak
            // olarak yeterli, ini'deki path alanı başka diske işaret edebilir.
            var name = Path.GetFileNameWithoutExtension(iniFile);
            var directory = ResolveAvdDirectory(avdRoot, iniFile, name);

            if (directory is null)
            {
                continue;
            }

            entries.Add(new AvdEntry(
                name,
                directory,
                ReadSystemImageReference(Path.Combine(directory, "config.ini"))));
        }

        // config.ini'si olup .ini dosyası olmayan AVD'ler de kullanımdadır: atlanırsa
        // kullandıkları imaj "kullanılmıyor" sanılır ve silinir.
        foreach (var directory in SafeEnumerateDirectories(avdRoot, "*.avd"))
        {
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileNameWithoutExtension(directory);

            if (entries.Any(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            entries.Add(new AvdEntry(
                name,
                directory,
                ReadSystemImageReference(Path.Combine(directory, "config.ini"))));
        }

        return entries;
    }

    /// <summary>
    /// <c>config.ini</c> içindeki <c>image.sysdir.1</c> değerini normalize edilmiş
    /// imaj kimliğine çevirir (<c>"android-36/google_apis/x86_64"</c>); okunamazsa
    /// <c>null</c>.
    /// </summary>
    /// <param name="configPath"><c>config.ini</c> yolu.</param>
    public static string? ReadSystemImageReference(string configPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);

        string[] lines;

        try
        {
            if (!File.Exists(configPath))
            {
                return null;
            }

            lines = File.ReadAllLines(configPath);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
            // Okunamayan config "imaj kullanılmıyor" sayılmaz; çağıran bunu
            // kararsızlık olarak işler.
            return null;
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();

            if (!trimmed.StartsWith("image.sysdir.1", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var separator = trimmed.IndexOf('=');

            if (separator < 0)
            {
                continue;
            }

            return NormalizeImageReference(trimmed[(separator + 1)..]);
        }

        return null;
    }

    /// <summary>
    /// Imaj yolunu karşılaştırılabilir kimliğe çevirir: <c>system-images</c> öneki
    /// atılır, ayırıcılar tekleştirilir, baştaki/sondaki ayırıcılar silinir.
    /// </summary>
    /// <param name="raw"><c>config.ini</c>'deki ham değer veya diskteki göreli yol.</param>
    public static string NormalizeImageReference(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);

        var parts = raw
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(part => !string.Equals(part, "system-images", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return string.Join('/', parts);
    }

    private static string? ResolveAvdDirectory(string avdRoot, string iniFile, string name)
    {
        var sibling = Path.Combine(avdRoot, name + ".avd");

        if (Directory.Exists(sibling))
        {
            return sibling;
        }

        // ini içindeki path= satırı AVD'yi başka bir diske taşımış olabilir.
        try
        {
            foreach (var line in File.ReadAllLines(iniFile))
            {
                var trimmed = line.Trim();

                if (!trimmed.StartsWith("path=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var candidate = trimmed[5..].Trim();

                if (candidate.Length > 0 && Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private static IEnumerable<string> SafeEnumerateFiles(string path, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(path, pattern, Options);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string path, string pattern)
    {
        try
        {
            return Directory.EnumerateDirectories(path, pattern, Options);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static EnumerationOptions Options { get; } = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint
    };
}

/// <summary>Tek bir Android emülatörü (AVD).</summary>
/// <param name="Name">AVD adı.</param>
/// <param name="Directory"><c>&lt;ad&gt;.avd</c> klasörü.</param>
/// <param name="SystemImageReference">
/// Kullandığı imajın normalize edilmiş kimliği (<c>"android-36/google_apis/x86_64"</c>);
/// <c>config.ini</c> okunamadıysa <c>null</c>. ★ <c>null</c> "imaj kullanmıyor"
/// demek değil: hangi imajı kullandığı bilinmiyor.
/// </param>
public sealed record AvdEntry(string Name, string Directory, string? SystemImageReference);

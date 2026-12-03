namespace DevDiskCleaner.Core.Safety;

/// <summary>
/// ★ Uygulamanın en kritik bileşeni (plan §3). Her silme çağrısı istisnasız buradan
/// geçer: <see cref="AssertDeletable"/> çağırmayan silme kodu yazılmaz.
/// </summary>
/// <remarks>
/// Plandaki statik tasarımdan tek sapma: kural kapsamı (<see cref="IRuleScope"/>)
/// kurucuya verilir. Sebep plan §10'un kendi gereği — testlerin allow-list'i geçici
/// test ağacıyla sınırlamak zorunda olması. Statik global kapsamla bu yapılamaz.
/// </remarks>
public sealed class PathGuard
{
    /// <summary>
    /// Bu uzunluğun altındaki yollar (örn. <c>C:\a</c>) kök seviyesine fazla yakın
    /// sayılır ve reddedilir. Plan §3'teki 12 karakter eşiği.
    /// </summary>
    public const int MinimumPathLength = 12;

    private readonly IRuleScope _scope;
    private readonly string[] _neverDelete;

    /// <param name="scope">
    /// Silinmesine izin verilen kökler. Kapsam dışındaki hiçbir yol silinemez.
    /// </param>
    public PathGuard(IRuleScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        _scope = scope;
        _neverDelete = BuildNeverDeleteList();
    }

    /// <summary>
    /// Yolun silinebilir olduğunu doğrular. Geçerse çağıran silmeye devam edebilir;
    /// aksi halde <see cref="UnsafePathException"/> fırlatılır.
    /// </summary>
    /// <remarks>
    /// Var olmayan bir yol <b>güvensiz sayılmaz</b>: hedef tarama ile yürütme arasında
    /// silinmiş olabilir. Yokluğu yürütücü ele alır.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> null.</exception>
    /// <exception cref="UnsafePathException">
    /// Yol boş, kök/korunan klasör, reparse point, UNC/cihaz yolu, 8.3 kısa ad
    /// içeriyor veya hiçbir kuralın kapsamında değil.
    /// </exception>
    public void AssertDeletable(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (string.IsNullOrWhiteSpace(path))
        {
            throw new UnsafePathException(path, "boş yol");
        }

        // UNC ve cihaz yolları normalleştirmeden önce reddedilir: ağ paylaşımı veya
        // ham cihaz üzerinde silme bu uygulamanın işi değil.
        if (IsUncOrDevicePath(path))
        {
            throw new UnsafePathException(path, "UNC veya cihaz yolu");
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new UnsafePathException(path, "tam yol değil (göreli yol)");
        }

        // 8.3 kısa ad (PROGRA~1) HAM girdide kontrol edilir: Path.GetFullPath bazı
        // kısa adları uzun adına çevirir ve normalleştirme sonrası iz kalmaz.
        // Kısa ad hangi klasöre işaret ettiğini belirsizleştirir; uzun adıyla verilmesi şart.
        if (ContainsShortNameSegment(path))
        {
            throw new UnsafePathException(path, "8.3 kısa ad içeriyor");
        }

        string full;
        try
        {
            full = Normalize(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new UnsafePathException(path, "yol çözümlenemedi");
        }

        if (IsUncOrDevicePath(full))
        {
            throw new UnsafePathException(path, "UNC veya cihaz yolu");
        }

        // Normalleştirme sonrası ikinci kontrol: GetFullPath kısa adı çözmediyse
        // (var olmayan yol, farklı birim) burada yakalanır.
        if (ContainsShortNameSegment(full))
        {
            throw new UnsafePathException(path, "8.3 kısa ad içeriyor");
        }

        // Sürücü kökü (C:\, D:\)
        if (IsDriveRoot(full))
        {
            throw new UnsafePathException(path, "sürücü kökü");
        }

        // Korunan klasör kontrolü uzunluk kontrolünden ÖNCE gelir: "C:\Windows"
        // 10 karakterdir ve uzunluk kuralına takılırsa kullanıcı yanlış gerekçe görür.
        if (_neverDelete.Any(protectedPath => string.Equals(full, protectedPath, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UnsafePathException(path, "korunan sistem klasörü");
        }

        if (full.Length < MinimumPathLength)
        {
            throw new UnsafePathException(path, "yol köke çok yakın");
        }

        // Junction/symlink İZLENMEDEN reddedilir. AppData\Local altındaki eski uyumluluk
        // junction'ları kendilerine döner; recursive silme bunları izlerse profil yok olur.
        if (TryGetAttributes(full, out var attributes)
            && attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnsafePathException(path, "reparse point (junction/symlink)");
        }

        if (!_scope.IsWithinAnyKnownTarget(full))
        {
            throw new UnsafePathException(path, "hiçbir kuralın kapsamında değil");
        }
    }

    /// <summary>
    /// <see cref="AssertDeletable"/>'ın fırlatmayan hâli. Yalnızca raporlama/önizleme
    /// için; silme kararında <see cref="AssertDeletable"/> kullanılır.
    /// </summary>
    public bool IsDeletable(string path, out string? reason)
    {
        try
        {
            AssertDeletable(path);
            reason = null;
            return true;
        }
        catch (UnsafePathException exception)
        {
            reason = exception.Reason;
            return false;
        }
        catch (ArgumentNullException)
        {
            reason = "boş yol";
            return false;
        }
    }

    private static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);

        return full.Length > 3
            ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : full;
    }

    private static bool IsDriveRoot(string full)
        => full.Length <= 3 && full.Length >= 2 && full[1] == ':';

    private static bool IsUncOrDevicePath(string path)
    {
        var trimmed = path.TrimStart();

        return trimmed.StartsWith(@"\\", StringComparison.Ordinal)
            || trimmed.StartsWith("//", StringComparison.Ordinal);
    }

    private static bool ContainsShortNameSegment(string full)
    {
        foreach (var segment in full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            var tilde = segment.IndexOf('~');
            if (tilde <= 0 || tilde == segment.Length - 1)
            {
                continue;
            }

            // "AD~1" biçimi: tilde'den sonrası tamamen rakam.
            var suffix = segment[(tilde + 1)..];
            var extension = suffix.IndexOf('.');
            if (extension >= 0)
            {
                suffix = suffix[..extension];
            }

            if (suffix.Length > 0 && suffix.All(char.IsAsciiDigit))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetAttributes(string full, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(full);
            return true;
        }
        catch (Exception exception) when (exception is FileNotFoundException
                                              or DirectoryNotFoundException
                                              or UnauthorizedAccessException
                                              or IOException
                                              or ArgumentException
                                              or NotSupportedException)
        {
            // Yol yok veya okunamıyor. Yokluk güvensizlik değil; kapsam kontrolü
            // yine de çalışacak, bu yüzden burada karar verilmez.
            attributes = default;
            return false;
        }
    }

    private static string[] BuildNeverDeleteList()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var systemDrive = Path.GetPathRoot(windows);

        var candidates = new List<string?>
        {
            systemDrive,
            windows,
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetEnvironmentVariable("OneDrive"),
            Environment.GetEnvironmentVariable("OneDriveConsumer"),
            Environment.GetEnvironmentVariable("OneDriveCommercial")
        };

        // Kullanıcı profilinin kökündeki "C:\Users" de korunur; profil yolundan türetilir.
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            candidates.Add(Path.GetDirectoryName(profile));
        }

        return [.. candidates
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
            .Select(candidate => Normalize(candidate!))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}

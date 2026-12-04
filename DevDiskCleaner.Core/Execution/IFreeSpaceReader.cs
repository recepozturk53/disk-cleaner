namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Bir yolun bulunduğu birimin boş alanını okur. Plan §8 adım 4: her hedef sonrası
/// <b>gerçek</b> boş alan ölçülür — tahmin ile teslim edilen arasındaki fark burada
/// görülür.
/// </summary>
public interface IFreeSpaceReader
{
    /// <summary>
    /// Yolun birimindeki boş bayt sayısı; okunamazsa <c>null</c>. <c>null</c> ile 0
    /// karıştırılmaz: biri "ölçemedim", diğeri "disk dolu".
    /// </summary>
    /// <param name="path">Herhangi bir yol; birimi bundan türetilir.</param>
    long? TryGetFreeBytes(string path);
}

/// <summary>
/// <see cref="DriveInfo"/> tabanlı uygulama.
/// </summary>
public sealed class DriveFreeSpaceReader : IFreeSpaceReader
{
    /// <inheritdoc />
    public long? TryGetFreeBytes(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));

            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);

            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or IOException
                                              or UnauthorizedAccessException
                                              or NotSupportedException)
        {
            return null;
        }
    }
}

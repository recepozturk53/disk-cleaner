using System.Runtime.InteropServices;

namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// <see cref="IDiskUsageReader"/>'ın Windows uygulaması: fiziksel boyutu
/// <c>GetCompressedFileSizeW</c> ile okur.
/// </summary>
/// <remarks>
/// <para>
/// Plan §2: oturumun en büyük hatası buradan çıktı. <c>FileInfo.Length</c> sparse
/// dosyalarda yalan söyler — 512 GB mantıksal, 1,8 GB fiziksel bir
/// <c>userdata.img</c> taramayı 740 GB gösterdi.
/// </para>
/// <para>
/// P/Invoke her dosya için pahalıdır; bu yüzden yalnızca <see cref="FileAttributes.SparseFile"/>
/// veya <see cref="FileAttributes.Compressed"/> bayrağı varsa çağrılır. Bu optimizasyon
/// olmadan büyük ağaçların taraması dakikalar sürer.
/// </para>
/// </remarks>
public sealed class Win32DiskUsageReader : IDiskUsageReader
{
    private const uint InvalidFileSize = 0xFFFFFFFF;

    /// <inheritdoc />
    public FileSize Measure(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        long logical;
        FileAttributes attributes;

        try
        {
            logical = file.Length;
            attributes = file.Attributes;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Okunamayan dosya taramayı durdurmaz; ölçülemeyen boyut 0 sayılır ve
            // çağıran hedefi PartiallyDenied olarak işaretler.
            return new FileSize(0, 0, false);
        }

        var sparseOrCompressed = attributes.HasFlag(FileAttributes.SparseFile)
            || attributes.HasFlag(FileAttributes.Compressed);

        if (!sparseOrCompressed)
        {
            return new FileSize(logical, logical, false);
        }

        var allocated = GetAllocatedSize(LongPath.Prefix(file.FullName));

        return new FileSize(logical, allocated, true);
    }

    /// <summary>
    /// Dosyanın diskte kapladığı bayt sayısı. Okunamazsa 0 döner — çökmez,
    /// çünkü tek bir ölçülemeyen dosya taramayı bitirmemeli.
    /// </summary>
    public static long GetAllocatedSize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var low = GetCompressedFileSizeW(path, out var high);

        if (low == InvalidFileSize)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 0)
            {
                return 0; // erişim yok / yol uzun → 0 say, çökme yok
            }
        }

        return ((long)high << 32) | low;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetCompressedFileSizeW(string lpFileName, out uint high);
}

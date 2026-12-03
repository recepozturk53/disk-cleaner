namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Tarama sırasındaki tolere edilen hataların sayacı. Plan §4: "0 GB" ile
/// "ölçemedim" karıştırılmamalı — bu sayaçlar durumu belirler.
/// </summary>
/// <remarks>
/// Akış halindeki tarama (<c>IAsyncEnumerable</c>) geri dönüş değeriyle sayaç
/// taşıyamaz; bu yüzden sayaç ayrı bir nesne olarak geçirilir. Sayımlar
/// <see cref="Interlocked"/> ile yapılır: hedefler arası paralel tarama aynı
/// örneği paylaşabilir.
/// </remarks>
public sealed class ScanCounters
{
    private int _deniedPaths;
    private int _skippedReparsePoints;

    /// <summary>Erişim reddi veya okuma hatası nedeniyle atlanan yol sayısı.</summary>
    public int DeniedPaths => Volatile.Read(ref _deniedPaths);

    /// <summary>İzlenmeden atlanan junction/symlink sayısı.</summary>
    public int SkippedReparsePoints => Volatile.Read(ref _skippedReparsePoints);

    internal void RecordDenied() => Interlocked.Increment(ref _deniedPaths);

    internal void RecordSkippedReparsePoint() => Interlocked.Increment(ref _skippedReparsePoints);
}

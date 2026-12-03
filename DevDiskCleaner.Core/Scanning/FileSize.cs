namespace DevDiskCleaner.Core.Scanning;

/// <summary>Bir dosyanın iki boyutu: raporlanan kazanç <see cref="AllocatedBytes"/>.</summary>
/// <param name="LogicalBytes">Dosya boyutları toplamı (<c>FileInfo.Length</c>).</param>
/// <param name="AllocatedBytes">★ Diskte gerçekten kaplanan yer.</param>
/// <param name="IsSparseOrCompressed">
/// Sparse/sıkıştırılmış ise <c>true</c>. UI farkı açıklamak için kullanır:
/// "512 GB (diskte 1,8 GB — sparse dosya)".
/// </param>
public readonly record struct FileSize(long LogicalBytes, long AllocatedBytes, bool IsSparseOrCompressed);

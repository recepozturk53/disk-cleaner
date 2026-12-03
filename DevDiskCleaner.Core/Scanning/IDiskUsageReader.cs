namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Bir dosyanın diskte gerçekten kapladığı yeri okur. Plan §2: kazanç tahmini
/// <b>her zaman</b> fiziksel (allocated) boyuttan yapılır, mantıksal boyuttan değil.
/// </summary>
public interface IDiskUsageReader
{
    /// <summary>
    /// Dosyanın mantıksal ve fiziksel boyutunu döndürür.
    /// </summary>
    /// <param name="file">Boyutu okunacak dosya.</param>
    /// <remarks>
    /// Sparse veya sıkıştırılmış olmayan dosyalarda fiziksel boyut için pahalı
    /// P/Invoke yapılmaz; mantıksal boyut kullanılır (plan §2 performans notu).
    /// Okuma başarısız olursa fırlatmaz — 0 döner, tarama devam eder.
    /// </remarks>
    FileSize Measure(FileInfo file);
}

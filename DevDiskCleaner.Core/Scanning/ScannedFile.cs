namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Tarama sırasında akış halinde verilen tek dosya. Plan §4: dosya listeleri
/// bellekte biriktirilmez — oturumda tüm listeyi tutan bir script OOM ile öldü.
/// Bu kayıtlar tüketilip toplanır, listeye alınmaz.
/// </summary>
/// <param name="FullPath">Dosyanın tam yolu, <c>\\?\</c> öneki olmadan.</param>
/// <param name="Size">Mantıksal ve fiziksel boyut.</param>
/// <param name="LastWriteUtc">Son yazma zamanı; okunamazsa <c>null</c>.</param>
public readonly record struct ScannedFile(string FullPath, FileSize Size, DateTime? LastWriteUtc);

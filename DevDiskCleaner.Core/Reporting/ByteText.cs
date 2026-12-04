using System.Globalization;

namespace DevDiskCleaner.Core.Reporting;

/// <summary>
/// Bayt sayılarını Türkçe okunur metne çevirir (binlik ayırıcı nokta, ondalık virgül).
/// </summary>
/// <remarks>
/// Core içinde olmasının sebebi: rapor dışa aktarma Core'da yapılıyor ve UI ile CLI
/// aynı metni üretmeli. UI'ın kendi biçimleyicisi görünen etiketler için kalır.
/// </remarks>
public static class ByteText
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    /// <summary>
    /// Bayt sayısını birimli metne çevirir (<c>"47,9 GB"</c>).
    /// </summary>
    /// <param name="bytes">Bayt sayısı; negatif değer 0 sayılır.</param>
    public static string Format(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var culture = CultureInfo.GetCultureInfo("tr-TR");

        return unit == 0
            ? string.Create(culture, $"{bytes:N0} B")
            : string.Create(culture, $"{value:N1} {Units[unit]}");
    }
}

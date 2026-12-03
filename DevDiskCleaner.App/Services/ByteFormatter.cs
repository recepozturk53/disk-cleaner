using System;
using System.Globalization;

namespace DevDiskCleaner.App.Services;

/// <summary>Bayt değerlerini Türkçe biçimde (virgüllü ondalık) gösterir.</summary>
public static class ByteFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    /// <summary>
    /// Boyutu okunabilir birime çevirir. Negatif değer beklenmez; gelirse 0 sayılır.
    /// </summary>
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
            ? string.Format(culture, "{0:0} {1}", value, Units[unit])
            : string.Format(culture, "{0:0.##} {1}", value, Units[unit]);
    }
}

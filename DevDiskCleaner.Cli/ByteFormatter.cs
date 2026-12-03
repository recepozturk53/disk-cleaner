using System.Globalization;

namespace DevDiskCleaner.Cli;

/// <summary>Bayt değerlerini Türkçe biçimde (virgüllü ondalık) yazar.</summary>
internal static class ByteFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string Format(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Format(Turkish, "{0:0.##} {1}", value, Units[unit]);
    }
}

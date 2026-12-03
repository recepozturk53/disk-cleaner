namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Kural dosyasındaki ortam değişkenli yolları (<c>%LOCALAPPDATA%\uv\cache</c>)
/// çözer.
/// </summary>
/// <remarks>
/// Çözülemeyen değişken sessizce geçilmez: <c>%LOCALAPPDATA%</c> tanımsızsa
/// <c>Environment.ExpandEnvironmentVariables</c> metni <b>olduğu gibi</b> döndürür
/// ve ortaya "%LOCALAPPDATA%\uv" gibi göreli bir yol çıkar. Böyle bir yol çalışma
/// dizinine göre çözülür — yanlış klasöre dokunma riski. Bu yüzden çözülemeyen yol
/// <c>null</c> sayılır ve hedef atlanır.
/// </remarks>
public static class PathExpander
{
    /// <summary>
    /// Yolu çözer. Çözülemezse (tanımsız değişken, göreli sonuç, geçersiz karakter)
    /// <c>false</c> döner ve çağıran hedefi atlar.
    /// </summary>
    /// <param name="raw">Kural dosyasındaki ham yol.</param>
    /// <param name="expanded">Çözülmüş tam yol; başarısızlıkta <c>null</c>.</param>
    public static bool TryExpand(string? raw, out string? expanded)
    {
        expanded = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = Environment.ExpandEnvironmentVariables(raw);

        // Çözülmemiş değişken kalmışsa yol güvenilmez.
        if (text.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        if (!Path.IsPathFullyQualified(text))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(text);
            expanded = full.Length > 3
                ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : full;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException
                                             or NotSupportedException
                                             or PathTooLongException)
        {
            return false;
        }
    }
}

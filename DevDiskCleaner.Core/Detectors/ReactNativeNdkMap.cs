using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// React Native sürümünden o sürümün beklediği NDK sürümünü çözer (plan §5).
/// Tablo derlemeye gömülüdür ve kural dosyası gibi güncellenebilir.
/// </summary>
/// <remarks>
/// <para>
/// ★ Bu tablo neden var: oturumda RN 0.83 / Expo 55 <b>NDK 27.1.12297006</b>
/// gerektiriyordu, en yeni kurulu sürüm ise 28.2'ydi. "En yeni sürümü tut" kuralı
/// yanlış sürümü korur ve build'i kırar (kabul kriteri 6). Korunacak sürüm projenin
/// gerçek gereksiniminden türetilir.
/// </para>
/// <para>
/// Tabloda olmayan bir RN sürümü için en yakın <b>küçük-eşit</b> minor sürümün
/// girdisi kullanılır: yeni çıkmış bir RN sürümü eski bir NDK'yı korumaya devam eder.
/// Tablodaki en eski sürümden de küçükse sonuç <c>null</c> — tahmin edilmez, hedef
/// kararsız kalır ve hiçbir sürüm silinmez.
/// </para>
/// </remarks>
public static class ReactNativeNdkMap
{
    private const string ResourceName = "DevDiskCleaner.Core.Detectors.react-native-ndk-map.json";

    private static readonly Lazy<IReadOnlyList<NdkMapping>> Entries = new(Load);

    /// <summary>
    /// Verilen React Native sürümünün beklediği NDK sürümünü döndürür; eşleme
    /// bulunamazsa <c>null</c>.
    /// </summary>
    /// <param name="reactNativeVersion">
    /// <c>"0.83.1"</c>, <c>"0.76"</c> gibi sürüm metni. Önündeki <c>^</c>/<c>~</c>
    /// gibi işaretler yok sayılır.
    /// </param>
    public static string? ResolveNdkVersion(string? reactNativeVersion)
    {
        if (!TryParseMinor(reactNativeVersion, out var major, out var minor))
        {
            return null;
        }

        NdkMapping? best = null;

        foreach (var entry in Entries.Value)
        {
            if (!TryParseMinor(entry.ReactNative, out var entryMajor, out var entryMinor))
            {
                continue;
            }

            // Küçük-eşit en büyük girdi: tabloda olmayan yeni bir RN sürümü, bilinen
            // son sürümün NDK'sını korur. Tahmin yukarı doğru yapılmaz.
            if (entryMajor > major || (entryMajor == major && entryMinor > minor))
            {
                continue;
            }

            if (best is null
                || entryMajor > best.ParsedMajor
                || (entryMajor == best.ParsedMajor && entryMinor > best.ParsedMinor))
            {
                best = entry with { ParsedMajor = entryMajor, ParsedMinor = entryMinor };
            }
        }

        return best?.Ndk;
    }

    /// <summary>Tablodaki tüm eşlemeler; kural düzenleyici ve testler için.</summary>
    public static IReadOnlyList<NdkMapping> All => Entries.Value;

    private static bool TryParseMinor(string? version, out int major, out int minor)
    {
        major = 0;
        minor = 0;

        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        var trimmed = version.Trim().TrimStart('^', '~', '=', 'v', 'V', '>', '<', ' ');
        var parts = trimmed.Split('.', StringSplitOptions.TrimEntries);

        if (parts.Length < 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor))
        {
            return false;
        }

        return true;
    }

    private static IReadOnlyList<NdkMapping> Load()
    {
        using var stream = typeof(ReactNativeNdkMap).Assembly.GetManifestResourceStream(ResourceName);

        if (stream is null)
        {
            // Tablo okunamazsa sonuç boştur: hiçbir NDK sürümü "kullanılıyor" sayılmaz
            // ve bu yüzden hiçbiri silinmez. Sessizce "hepsi silinebilir" denmez.
            return [];
        }

        try
        {
            var document = JsonSerializer.Deserialize<NdkMapDocument>(stream, RuleJsonOptions);

            return document?.Entries is { Count: > 0 } entries ? entries : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static JsonSerializerOptions RuleJsonOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private sealed class NdkMapDocument
    {
        [JsonPropertyName("entries")]
        public List<NdkMapping>? Entries { get; set; }
    }
}

/// <summary>Tek bir React Native → NDK eşlemesi.</summary>
/// <param name="ReactNative">React Native sürümü (<c>"0.83"</c>).</param>
/// <param name="Ndk">O sürümün beklediği NDK klasör adı (<c>"27.1.12297006"</c>).</param>
public sealed record NdkMapping(
    [property: JsonPropertyName("reactNative")] string ReactNative,
    [property: JsonPropertyName("ndk")] string Ndk)
{
    [JsonIgnore]
    internal int ParsedMajor { get; init; }

    [JsonIgnore]
    internal int ParsedMinor { get; init; }
}

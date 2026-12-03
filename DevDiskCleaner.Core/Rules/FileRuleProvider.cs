using System.Text.Json;

namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Diskten kural dosyası okur: <c>%APPDATA%\DevDiskCleaner\rules.json</c> veya
/// <c>--rules &lt;path&gt;</c> ile verilen dosya (plan §6).
/// </summary>
public sealed class FileRuleProvider : IRuleProvider
{
    private readonly string _path;

    /// <param name="path">Okunacak dosya. Yok ise <see cref="ReadAsync"/> <c>null</c> döner.</param>
    public FileRuleProvider(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    /// <inheritdoc />
    public string Source => _path;

    /// <summary>
    /// Kullanıcı kural dosyasının varsayılan yolu:
    /// <c>%APPDATA%\DevDiskCleaner\rules.json</c>.
    /// </summary>
    public static string DefaultUserRulesPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DevDiskCleaner",
        "rules.json");

    /// <inheritdoc />
    public async Task<RuleDocument?> ReadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_path))
        {
            // Kural dosyası olmaması normal: kullanıcı hiç özelleştirme yapmamış olabilir.
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(_path);

            var document = await JsonSerializer
                .DeserializeAsync<RuleDocument>(stream, RuleJson.Options, ct)
                .ConfigureAwait(false);

            return document ?? throw new RuleFormatException(Source, "dosya boş");
        }
        catch (JsonException exception)
        {
            throw new RuleFormatException(Source, "geçersiz JSON", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new RuleFormatException(Source, "dosya okunamadı", exception);
        }
    }
}

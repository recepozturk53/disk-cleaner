using System.Text.Json;

namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Kural belgesini diskten değil, verilen metinden okur.
/// </summary>
/// <remarks>
/// Kural düzenleyicisi (Faz 5) için var: kullanıcının yazdığı JSON <b>kaydedilmeden
/// önce</b> gerçek <see cref="RuleLoader" />'dan geçirilir. Doğrulamayı ayrı bir
/// kod yolu yapsaydı, kaydedilen dosya ile yüklenen dosya farklı kurallara göre
/// denetlenirdi — risk düşürme engeli gibi kapılar kaçabilirdi.
/// </remarks>
public sealed class TextRuleProvider : IRuleProvider
{
    private readonly string _json;

    /// <param name="json">Ham kural JSON'u.</param>
    /// <param name="source">Hata iletilerinde görünecek kaynak adı.</param>
    public TextRuleProvider(string json, string source = "düzenleyici")
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        _json = json;
        Source = source;
    }

    /// <inheritdoc />
    public string Source { get; }

    /// <inheritdoc />
    public Task<RuleDocument?> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(_json))
        {
            throw new RuleFormatException(Source, "metin boş");
        }

        try
        {
            var document = JsonSerializer.Deserialize<RuleDocument>(_json, RuleJson.Options);

            return Task.FromResult<RuleDocument?>(
                document ?? throw new RuleFormatException(Source, "metin boş"));
        }
        catch (JsonException exception)
        {
            throw new RuleFormatException(Source, "geçersiz JSON", exception);
        }
    }
}

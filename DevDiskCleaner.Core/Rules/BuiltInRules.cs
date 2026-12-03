using System.Reflection;
using System.Text.Json;

namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Gömülü varsayılan kurallar (plan §6). Uygulamanın yanında dosya taşımadan
/// çalışabilmesi için derlemeye kaynak olarak gömülür.
/// </summary>
/// <remarks>
/// Faz 2 kapsamı: yalnızca <see cref="RiskLevel.Safe"/> hedefler — geçici klasörler,
/// paket önbellekleri, GPU/IDE/tarayıcı önbellekleri. Tarayıcı hedefleri plan §5
/// gereği <b>sadece</b> <c>Cache</c>/<c>Code Cache</c>/<c>GPUCache</c> alt yollarını
/// işaret eder, profil kökünü asla: profil kökü şifre ve çerez içerir.
/// </remarks>
public sealed class BuiltInRules : IRuleProvider
{
    private const string ResourceName = "DevDiskCleaner.Core.Rules.built-in-rules.json";

    /// <inheritdoc />
    public string Source => "gömülü";

    /// <inheritdoc />
    public Task<RuleDocument?> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        using var stream = typeof(BuiltInRules).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new RuleFormatException(Source, "gömülü kural kaynağı derlemede bulunamadı");

        try
        {
            var document = JsonSerializer.Deserialize<RuleDocument>(stream, RuleJson.Options)
                ?? throw new RuleFormatException(Source, "gömülü kural kaynağı boş");

            return Task.FromResult<RuleDocument?>(document);
        }
        catch (JsonException exception)
        {
            throw new RuleFormatException(Source, "gömülü kural kaynağı ayrıştırılamadı", exception);
        }
    }

    /// <summary>
    /// Gömülü kuralların ham metni. Kural düzenleyicinin (Faz 5) başlangıç şablonu
    /// olarak kullanılır.
    /// </summary>
    public static string ReadRawJson()
    {
        using var stream = typeof(BuiltInRules).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new RuleFormatException("gömülü", "gömülü kural kaynağı derlemede bulunamadı");
        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }
}

using System.Text.Json;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Rules;

/// <summary>Test JSON'larını <see cref="RuleDocument"/>'a çeviren yardımcı.</summary>
internal static class RuleDocumentReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    internal static RuleDocument Parse(string json)
        => JsonSerializer.Deserialize<RuleDocument>(json, Options)
            ?? throw new InvalidOperationException("Test JSON'u ayrıştırılamadı.");
}

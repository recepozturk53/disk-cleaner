using System.Text.Json;

namespace DevDiskCleaner.Core.Rules;

/// <summary>Kural dosyalarının ayrıştırma ayarları; tüm kaynaklarda aynı olmalı.</summary>
internal static class RuleJson
{
    /// <summary>
    /// Yorumlara ve sondaki virgüle izin verilir: kural dosyası elle düzenlenir,
    /// katı JSON kullanıcıyı gereksiz yere engeller.
    /// </summary>
    internal static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };
}

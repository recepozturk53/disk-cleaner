using System.Text.Json.Serialization;

namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Kural dosyasının JSON şeması (plan §6). Kod sabit kalır, kurallar güncellenir.
/// </summary>
/// <remarks>
/// Bu tipler ham girdidir: alanların hiçbiri doğrulanmış sayılmaz.
/// <see cref="RuleLoader"/> doğrulamayı yapar ve geçersiz hedefleri eler.
/// </remarks>
public sealed class RuleDocument
{
    /// <summary>
    /// Şema sürümü. <see cref="RuleLoader.SupportedSchemaVersion"/>'dan farklıysa
    /// dosya reddedilir: tanınmayan bir şemayı "yorumlamaya çalışmak" yanlış yol silebilir.
    /// </summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    /// <summary>Hedef tanımları.</summary>
    [JsonPropertyName("targets")]
    public List<RuleTargetDefinition> Targets { get; set; } = [];
}

/// <summary>Kural dosyasındaki tek hedef tanımı (ham, doğrulanmamış).</summary>
public sealed class RuleTargetDefinition
{
    /// <summary>Kararlı kimlik; birleştirmede anahtar.</summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <inheritdoc cref="CleanupTarget.DisplayName" />
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    /// <inheritdoc cref="CleanupTarget.Category" />
    [JsonPropertyName("category")]
    public string? Category { get; set; }

    /// <inheritdoc cref="CleanupTarget.Risk" />
    [JsonPropertyName("risk")]
    public string? Risk { get; set; }

    /// <inheritdoc cref="CleanupTarget.Detector" />
    [JsonPropertyName("detector")]
    public string? Detector { get; set; }

    /// <summary>Hedefin yolu; <c>%LOCALAPPDATA%</c> gibi değişkenler içerebilir.</summary>
    [JsonPropertyName("path")]
    public string? Path { get; set; }

    /// <summary><see cref="CleanupMethod.DeleteFiles"/> için yol listesi.</summary>
    [JsonPropertyName("paths")]
    public List<string>? Paths { get; set; }

    /// <summary>Temizleme yöntemi.</summary>
    [JsonPropertyName("method")]
    public RuleMethodDefinition? Method { get; set; }

    /// <summary>Araç komutu başarısız olursa uygulanacak yöntem.</summary>
    [JsonPropertyName("fallback")]
    public RuleMethodDefinition? Fallback { get; set; }

    /// <inheritdoc cref="CleanupTarget.SafetyRationale" />
    [JsonPropertyName("safetyRationale")]
    public string? SafetyRationale { get; set; }

    /// <inheritdoc cref="CleanupTarget.Consequence" />
    [JsonPropertyName("consequence")]
    public string? Consequence { get; set; }

    /// <inheritdoc cref="CleanupTarget.RequiresExplicitConsent" />
    [JsonPropertyName("requiresExplicitConsent")]
    public bool? RequiresExplicitConsent { get; set; }

    /// <inheritdoc cref="CleanupTarget.EnabledByDefault" />
    [JsonPropertyName("enabledByDefault")]
    public bool? EnabledByDefault { get; set; }

    /// <inheritdoc cref="CleanupTarget.ItemizedConsent" />
    [JsonPropertyName("itemizedConsent")]
    public bool? ItemizedConsent { get; set; }

    /// <inheritdoc cref="CleanupTarget.RequiresElevation" />
    [JsonPropertyName("requiresElevation")]
    public bool? RequiresElevation { get; set; }

    /// <inheritdoc cref="CleanupTarget.BlockingProcesses" />
    [JsonPropertyName("blockingProcesses")]
    public List<string>? BlockingProcesses { get; set; }

    /// <summary>
    /// <c>false</c> ise bu kimlikteki hedef sonuçtan çıkarılır. Kullanıcı kuralı
    /// gömülü bir hedefi böyle devre dışı bırakır (plan §6).
    /// </summary>
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; set; }
}

/// <summary>Kural dosyasındaki yöntem tanımı (ham, doğrulanmamış).</summary>
public sealed class RuleMethodDefinition
{
    /// <summary>
    /// <c>ClearDirectoryContents</c>, <c>DeleteDirectory</c>, <c>DeleteFiles</c>,
    /// <c>ToolCommand</c>, <c>ItemCommand</c>, <c>ItemPaths</c> veya <c>KeepVersions</c>.
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    /// <summary>Yöntemin kendi yolu; verilmezse hedefin <c>path</c> alanı kullanılır.</summary>
    [JsonPropertyName("path")]
    public string? Path { get; set; }

    /// <summary><c>DeleteFiles</c> için yol listesi.</summary>
    [JsonPropertyName("paths")]
    public List<string>? Paths { get; set; }

    /// <summary><c>ToolCommand</c> için çalıştırılacak program.</summary>
    [JsonPropertyName("exe")]
    public string? Exe { get; set; }

    /// <summary><c>ToolCommand</c> için argümanlar.</summary>
    [JsonPropertyName("args")]
    public string? Args { get; set; }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using DevDiskCleaner.Core.Execution;

namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yükseltilmiş yardımcı sürecin kanala yazdığı sonuç (plan §9).
/// </summary>
/// <remarks>
/// Yardımcı süreç biter, raporu bu nesne taşır. Rapor <b>hedef başına</b> gelir:
/// yükseltilmiş tarafta neyin silindiği, neyin atlandığı ve neden atlandığı
/// normal süreçteki raporla aynı ayrıntıda olmalı — yoksa kullanıcı "yönetici
/// kısmında ne oldu" sorusunu yanıtlayamaz.
/// </remarks>
public sealed record ElevationResponse
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <inheritdoc cref="ElevationRequest.CurrentVersion" />
    [JsonPropertyName("version")]
    public int Version { get; init; } = ElevationRequest.CurrentVersion;

    /// <summary>Yardımcı sürecin işi kabul edip çalıştırıp çalıştırmadığı.</summary>
    [JsonPropertyName("status")]
    public ElevationStatus Status { get; init; } = ElevationStatus.Failed;

    /// <summary>
    /// Reddin veya hatanın Türkçe sebebi; başarıda <c>null</c>. UI bunu olduğu
    /// gibi gösterir.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>Hedef başına sonuçlar; iş yapılmadıysa boş.</summary>
    [JsonPropertyName("results")]
    public IReadOnlyList<ElevatedTargetResult> Results { get; init; } = [];

    /// <summary>Yükseltilmiş tarafta kazanılan toplam bayt.</summary>
    [JsonIgnore]
    public long TotalFreedBytes => Results.Sum(result => result.FreedBytes);

    /// <summary>Tek satır JSON'a çevirir.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, SerializerOptions);

    /// <summary>
    /// JSON'u ayrıştırır; bozuk metinde <c>null</c> döner (istisna fırlamaz).
    /// </summary>
    /// <param name="json">Kanaldan okunan satır.</param>
    public static ElevationResponse? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var response = JsonSerializer.Deserialize<ElevationResponse>(json, SerializerOptions);

            return response?.Version == ElevationRequest.CurrentVersion ? response : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reddedilen istek için yanıt üretir.</summary>
    /// <param name="reason">Türkçe ret gerekçesi.</param>
    public static ElevationResponse Reject(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new ElevationResponse { Status = ElevationStatus.Rejected, Message = reason };
    }

    /// <summary>Yürütme raporundan yanıt üretir.</summary>
    /// <param name="report">Yükseltilmiş süreçte üretilen rapor.</param>
    public static ElevationResponse FromReport(ExecutionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new ElevationResponse
        {
            Status = report.Cancelled ? ElevationStatus.Cancelled : ElevationStatus.Completed,
            Results =
            [
                .. report.Results.Select(result => new ElevatedTargetResult
                {
                    TargetId = result.Target.Id,
                    DisplayName = result.Target.DisplayName,
                    Outcome = result.Outcome,
                    FreedBytes = result.FreedBytes,
                    DeletedFileCount = result.DeletedFileCount,
                    FailedFileCount = result.FailedFileCount,
                    Detail = result.Detail
                })
            ]
        };
    }
}

/// <summary>Yükseltilmiş tarafta tek bir hedefin sonucu.</summary>
public sealed record ElevatedTargetResult
{
    /// <summary>Hedefin kural id'si.</summary>
    [JsonPropertyName("targetId")]
    public required string TargetId { get; init; }

    /// <summary>Kullanıcıya gösterilen ad.</summary>
    [JsonPropertyName("displayName")]
    public required string DisplayName { get; init; }

    /// <summary>Sonuç türü.</summary>
    [JsonPropertyName("outcome")]
    public required CleanupOutcome Outcome { get; init; }

    /// <summary>Kazanılan bayt (<see cref="Scanning.FileSize.AllocatedBytes" /> temelli).</summary>
    [JsonPropertyName("freedBytes")]
    public long FreedBytes { get; init; }

    /// <summary>Silinen dosya sayısı.</summary>
    [JsonPropertyName("deletedFileCount")]
    public int DeletedFileCount { get; init; }

    /// <summary>Silinemeyen dosya sayısı.</summary>
    [JsonPropertyName("failedFileCount")]
    public int FailedFileCount { get; init; }

    /// <summary>Atlama veya hata gerekçesi.</summary>
    [JsonPropertyName("detail")]
    public string? Detail { get; init; }
}

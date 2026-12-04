using System.Globalization;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Docker hedeflerini zenginleştirir: daemon ayakta mı, hangi volume'ler hiçbir
/// konteynere bağlı değil (plan §5).
/// </summary>
/// <remarks>
/// <para>
/// ★ <b>Daemon kontrolü</b> (kabul kriteri 5): Docker kapalıyken
/// <c>docker system df</c> sıfır değer döndürür ve bu "temiz" gibi görünür —
/// oturumda tam bu oldu. Detector önce <c>docker info</c> ile sunucu sürümünü sorar;
/// boşsa sonuç <see cref="DetectionStatus.Unavailable"/> olur ve UI "0 GB" değil
/// "ölçülemedi" gösterir.
/// </para>
/// <para>
/// ★ <b>Volume kuralı</b>: oturumda 43 volume'den 36'sı "kullanılmıyor" görünüyordu
/// ama içlerinde <c>blackcave_postgres_data</c>, <c>cosmos-bot_postgres_data</c>,
/// <c>vfs_db_data</c> vardı — gerçek veritabanı verisi. Bu yüzden
/// <c>docker volume prune</c> bu kategoride <b>hiç kullanılmaz</b>: volume'ler tek
/// tek listelenir ve her biri ayrı onaylanır.
/// </para>
/// <para>
/// Elle <c>.vhdx</c> silmek yasaktır (bozulma riski); build cache ve dangling imaj
/// hedefleri Docker'ın kendi <c>prune</c> komutlarını kullanır ve detector onlar için
/// yalnızca daemon durumunu doğrular.
/// </para>
/// </remarks>
public sealed class DockerDetector : IToolDetector
{
    /// <summary>Kural dosyasındaki <c>detector</c> değeri.</summary>
    public const string DetectorName = "Docker";

    /// <summary>Docker komutlarına ayrılan süre; daemon kapalıysa komut asılı kalabilir.</summary>
    public static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);

    private readonly ICommandRunner _commands;
    private readonly string _exe;

    /// <param name="commands">Komut çalıştırıcı.</param>
    /// <param name="exe">Docker çalıştırılabiliri; varsayılan <c>docker</c>.</param>
    public DockerDetector(ICommandRunner commands, string exe = "docker")
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentException.ThrowIfNullOrWhiteSpace(exe);

        _commands = commands;
        _exe = exe;
    }

    /// <inheritdoc />
    public string Name => DetectorName;

    /// <inheritdoc />
    public async Task<DetectionResult> DetectAsync(
        CleanupTarget target,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var state = await CheckDaemonAsync(ct).ConfigureAwait(false);

        if (state is not DaemonState.Running)
        {
            return state switch
            {
                // Docker kurulu değil: hedef gerçekten yok.
                DaemonState.NotInstalled => DetectionResult.NotInstalled(
                    "Docker bu makinede kurulu değil."),

                // ★ "0 GB" değil "ölçülemedi": daemon kapalıyken Docker sıfır bildirir.
                _ => DetectionResult.Unavailable(
                    "Docker daemon çalışmıyor — kullanım ölçülemedi. Docker Desktop'ı "
                    + "açıp yeniden tarayın.")
            };
        }

        // Volume hedefi tek tek onay ister; diğer Docker hedefleri (build cache,
        // dangling imaj, durmuş konteyner) kendi prune komutlarıyla çalışır ve
        // detector'dan yalnızca daemon onayı bekler.
        if (!target.Id.Contains("volume", StringComparison.OrdinalIgnoreCase))
        {
            return DetectionResult.Detected("Docker daemon çalışıyor.");
        }

        return await DetectVolumesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Daemon durumunu sorar. ★ Bu kontrol atlanırsa Docker kapalıyken "temiz"
    /// sonucu üretilir (kabul kriteri 5).
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<DaemonState> CheckDaemonAsync(CancellationToken ct = default)
    {
        var result = await _commands
            .RunAsync(_exe, "info --format {{.ServerVersion}}", CommandTimeout, ct)
            .ConfigureAwait(false);

        if (result.ExitCode == -1)
        {
            // Süreç hiç başlatılamadı: araç yok (veya iptal edildi).
            return ct.IsCancellationRequested ? DaemonState.Unknown : DaemonState.NotInstalled;
        }

        // Çıkış kodu 0 olsa bile sunucu sürümü boşsa daemon konuşmuyor.
        return result.Succeeded && !string.IsNullOrWhiteSpace(result.StandardOutput)
            ? DaemonState.Running
            : DaemonState.Stopped;
    }

    private async Task<DetectionResult> DetectVolumesAsync(CancellationToken ct)
    {
        // Yalnızca "dangling" (hiçbir konteynere bağlı olmayan) volume'ler listelenir.
        var listed = await _commands
            .RunAsync(
                _exe,
                "volume ls --filter dangling=true --format {{.Name}}",
                CommandTimeout,
                ct)
            .ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            return DetectionResult.Unavailable(
                "Docker volume listesi okunamadı — hiçbir volume silinmedi: "
                + (listed.Message ?? "sebep bilinmiyor"));
        }

        var names = listed.StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (names.Length == 0)
        {
            return DetectionResult.WithItems([], "Bağlı olmayan Docker volume'ü yok.");
        }

        var sizes = await ReadVolumeSizesAsync(ct).ConfigureAwait(false);
        var items = new List<DetectedItem>(names.Length);

        foreach (var name in names)
        {
            ct.ThrowIfCancellationRequested();

            items.Add(new DetectedItem(
                name,
                name,
                sizes.GetValueOrDefault(name),
                null,
                null,
                // ★ Uyarı her öğede tekrar eder: kullanıcı listeyi tek tek okuyacak.
                "Veritabanı verisi içerebilir. Adı bir projeye ait görünüyorsa önce "
                + "o projeyi kontrol edin."));
        }

        return DetectionResult.WithItems(
            items,
            $"{items.Count} volume hiçbir konteynere bağlı değil. ★ Her biri ayrı "
            + "onaylanır; toplu silme (docker volume prune) kullanılmaz.");
    }

    private async Task<Dictionary<string, long?>> ReadVolumeSizesAsync(CancellationToken ct)
    {
        var sizes = new Dictionary<string, long?>(StringComparer.Ordinal);

        // Boyut yalnızca `system df -v` ile gelir ve bu komut yavaş olabilir;
        // başarısız olursa boyut "bilinmiyor" kalır, 0 yazılmaz.
        var result = await _commands
            .RunAsync(_exe, "system df -v --format {{json .}}", CommandTimeout, ct)
            .ConfigureAwait(false);

        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return sizes;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(result.StandardOutput);

            if (!document.RootElement.TryGetProperty("Volumes", out var volumes)
                || volumes.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return sizes;
            }

            foreach (var volume in volumes.EnumerateArray())
            {
                if (!volume.TryGetProperty("Name", out var name)
                    || name.GetString() is not { Length: > 0 } volumeName)
                {
                    continue;
                }

                sizes[volumeName] = volume.TryGetProperty("Size", out var size)
                    ? ParseDockerSize(size.GetString())
                    : null;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Beklenmeyen çıktı biçimi: boyutlar bilinmiyor kalır.
        }

        return sizes;
    }

    /// <summary>
    /// Docker'ın insan okunur boyutunu (<c>"1.23GB"</c>, <c>"512kB"</c>) bayta çevirir;
    /// çözülemezse <c>null</c>.
    /// </summary>
    /// <param name="text">Docker çıktısındaki boyut metni.</param>
    public static long? ParseDockerSize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        var digits = trimmed.TakeWhile(character => char.IsDigit(character) || character is '.' or ',').Count();

        if (digits == 0
            || !double.TryParse(
                trimmed[..digits].Replace(',', '.'),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value))
        {
            return null;
        }

        var unit = trimmed[digits..].Trim().ToUpperInvariant();

        // Docker SI önekleri kullanır (kB = 1000), ikilik değil.
        var multiplier = unit switch
        {
            "" or "B" => 1d,
            "KB" => 1_000d,
            "MB" => 1_000_000d,
            "GB" => 1_000_000_000d,
            "TB" => 1_000_000_000_000d,
            "KIB" => 1024d,
            "MIB" => 1024d * 1024,
            "GIB" => 1024d * 1024 * 1024,
            "TIB" => 1024d * 1024 * 1024 * 1024,
            _ => -1d
        };

        return multiplier < 0 ? null : (long)(value * multiplier);
    }
}

/// <summary>Docker daemon'ının durumu.</summary>
public enum DaemonState
{
    /// <summary>Daemon çalışıyor ve sorulara cevap veriyor.</summary>
    Running,

    /// <summary>
    /// Docker kurulu ama daemon konuşmuyor. ★ Bu durumda kullanım "0" değil
    /// "ölçülemedi" sayılır (kabul kriteri 5).
    /// </summary>
    Stopped,

    /// <summary>Docker bu makinede kurulu değil.</summary>
    NotInstalled,

    /// <summary>Durum sorulamadı (iptal).</summary>
    Unknown
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Ne silindiğinin kalıcı kaydı (plan §1, §8 adım 5): append-only JSONL.
/// </summary>
/// <remarks>
/// Silme geri alınamaz; kullanıcının sonradan "ne oldu" diye sorabileceği tek yer bu
/// dosya. Bu yüzden:
/// <list type="bullet">
/// <item>Dosya yalnızca <b>eklenir</b>, hiç yeniden yazılmaz.</item>
/// <item>Guard reddi ve hata da yazılır — başarısız iş de kayıt değeri taşır.</item>
/// <item>Günlüğe yazılamaması yürütmeyi <b>durdurmaz</b>: disk dolu olabilir, ki
/// bu uygulamanın kullanılma sebebidir. Hata <see cref="LastError"/>'a düşer.</item>
/// </list>
/// </remarks>
public sealed class ExecutionJournal
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private readonly string _path;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <param name="path">JSONL dosyasının yolu.</param>
    public ExecutionJournal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    /// <summary>Günlük dosyasının yolu.</summary>
    public string Path => _path;

    /// <summary>
    /// Yazma sırasında oluşan son hata; yürütme durmadığı için burada tutulur ve
    /// UI "günlük yazılamadı" uyarısı gösterebilir.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Varsayılan konum: <c>%LOCALAPPDATA%\DevDiskCleaner\journal.jsonl</c>.
    /// Kurallar <c>%APPDATA%</c>'da (roaming), günlük makineye özgü olduğu için
    /// <c>%LOCALAPPDATA%</c>'da tutulur.
    /// </summary>
    public static ExecutionJournal CreateDefault()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        return new ExecutionJournal(System.IO.Path.Combine(root, "DevDiskCleaner", "journal.jsonl"));
    }

    /// <summary>
    /// Tek sonucu günlüğe ekler. Yazma başarısız olursa istisna fırlatmaz.
    /// </summary>
    /// <param name="result">Yürütme sonucu.</param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task AppendAsync(TargetExecutionResult result, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(result);

        var entry = new JournalEntry(
            DateTimeOffset.UtcNow,
            result.Target.Id,
            result.Target.DisplayName,
            [.. result.Target.Method.AffectedPaths],
            result.Outcome.ToString(),
            result.FreedBytes,
            result.DeletedFileCount,
            result.FailedFileCount,
            result.UsedFallback,
            result.Detail);

        await WriteLineAsync(JsonSerializer.Serialize(entry, SerializerOptions), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Günlükteki tüm kayıtları okur. Bozuk satır atlanır: bir satırın bozulması
    /// geçmişin tamamını okunamaz yapmamalı.
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<IReadOnlyList<JournalEntry>> ReadAllAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        var entries = new List<JournalEntry>();

        try
        {
            using var reader = new StreamReader(_path, Encoding.UTF8);

            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    if (JsonSerializer.Deserialize<JournalEntry>(line, SerializerOptions) is { } entry)
                    {
                        entries.Add(entry);
                    }
                }
                catch (JsonException)
                {
                    // Bozuk satır atlanır; geri kalan geçmiş okunur.
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LastError = exception.Message;
        }

        return entries;
    }

    private async Task WriteLineAsync(string line, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var directory = System.IO.Path.GetDirectoryName(_path);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Append modu: geçmiş hiçbir koşulda üzerine yazılmaz.
            await using var stream = new FileStream(
                _path,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false));

            await writer.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or NotSupportedException)
        {
            // Günlük yazılamaması silmeyi iptal etmez: disk dolu olabilir.
            LastError = exception.Message;
        }
        finally
        {
            _writeLock.Release();
        }
    }
}

/// <summary>Günlükteki tek satır.</summary>
/// <param name="TimestampUtc">İşlem zamanı.</param>
/// <param name="TargetId">Hedef kimliği.</param>
/// <param name="DisplayName">Hedefin adı.</param>
/// <param name="Paths">Dokunulan yollar.</param>
/// <param name="Outcome">Sonuç (<see cref="CleanupOutcome"/> adı).</param>
/// <param name="FreedBytes">Gerçekten boşaltılan fiziksel boyut.</param>
/// <param name="DeletedFileCount">Silinen dosya sayısı.</param>
/// <param name="FailedFileCount">Silinemeyen dosya sayısı.</param>
/// <param name="UsedFallback">Araç komutu başarısız olup elle silmeye mi düşüldü?</param>
/// <param name="Detail">Hata/guard ret sebebi; yoksa <c>null</c>.</param>
public sealed record JournalEntry(
    DateTimeOffset TimestampUtc,
    string TargetId,
    string DisplayName,
    IReadOnlyList<string> Paths,
    string Outcome,
    long FreedBytes,
    int DeletedFileCount,
    int FailedFileCount,
    bool UsedFallback,
    string? Detail);

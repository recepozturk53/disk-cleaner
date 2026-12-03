using System.Runtime.CompilerServices;

namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Klasör ağacını akış halinde, iptal edilebilir ve hata toleranslı tarar.
/// </summary>
/// <remarks>
/// Plan §4'teki zorunlu davranışların her biri gerçek bir hatadan doğdu:
/// <list type="bullet">
/// <item>Erişim reddi taramayı öldürmez — sonuç <see cref="ScanStatus.PartiallyDenied"/> olur.</item>
/// <item>Reparse point'ler izlenmez (<see cref="FileAttributes.ReparsePoint"/> atlanır).</item>
/// <item>Sonuçlar biriktirilmez; <c>IAsyncEnumerable</c> ile akar (OOM'a karşı).</item>
/// <item>Hedef içinde sıralı, hedefler arasında paralel taranır — tek klasörde
/// paralellik diski kilitler.</item>
/// <item>Uzun yollar <c>\\?\</c> önekiyle okunur.</item>
/// </list>
/// </remarks>
public sealed class DirectoryScanner
{
    private readonly IDiskUsageReader _usageReader;

    /// <param name="usageReader">
    /// Dosya boyutlarını okuyan bileşen. Kazanç fiziksel boyuttan hesaplandığı için
    /// Windows'ta <see cref="Win32DiskUsageReader"/> verilir.
    /// </param>
    public DirectoryScanner(IDiskUsageReader usageReader)
    {
        ArgumentNullException.ThrowIfNull(usageReader);
        _usageReader = usageReader;
    }

    /// <summary>
    /// Klasör altındaki dosyaları akış halinde verir. Erişilemeyen alt klasörler
    /// atlanır, reparse point'ler izlenmez.
    /// </summary>
    /// <param name="path">Taranacak kök klasör.</param>
    /// <param name="counters">
    /// Erişim reddi ve atlanan reparse point sayaçları; çağıran sonucun güvenilirliğini
    /// bunlara göre belirler.
    /// </param>
    /// <param name="ct">İptal belirteci. Uzun süren her işlem iptal edilebilir olmalıdır.</param>
    public async IAsyncEnumerable<ScannedFile> EnumerateFilesAsync(
        string path,
        ScanCounters counters,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(counters);

        var options = CreateEnumerationOptions();
        var pending = new Stack<string>();
        pending.Push(path);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            var current = pending.Pop();

            foreach (var file in EnumerateFilesOfDirectory(current, options, counters, ct))
            {
                yield return file;
            }

            foreach (var subDirectory in EnumerateSubDirectories(current, options, counters))
            {
                pending.Push(subDirectory);
            }

            // Senkron döngüde iptale ve UI'a soluk alma payı bırak.
            await Task.Yield();
        }
    }

    /// <summary>
    /// Klasörün toplam boyutunu hesaplar. Dosyalar biriktirilmez; sayaçlar akış
    /// üzerinde toplanır.
    /// </summary>
    /// <param name="path">Taranacak kök klasör.</param>
    /// <param name="progress">İlerleme bildirimi; gerekmiyorsa <c>null</c>.</param>
    /// <param name="timeout">
    /// Bu hedefe ayrılan süre. Aşılırsa sonuç <see cref="ScanStatus.TimedOut"/> olur
    /// ve o ana kadarki kısmi boyut döner — yavaş bir hedef (ağ sürücüsü, OneDrive)
    /// tüm taramayı askıda bırakmamalı.
    /// </param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<DirectoryScanSummary> ScanAsync(
        string path,
        IProgress<ScanProgress>? progress = null,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!Directory.Exists(LongPath.Prefix(path)) && !Directory.Exists(path))
        {
            return new DirectoryScanSummary(path, 0, 0, 0, null, ScanStatus.NotFound, 0, 0);
        }

        var counters = new ScanCounters();
        long logical = 0;
        long allocated = 0;
        var fileCount = 0;
        DateTime? lastWrite = null;
        var status = ScanStatus.Ok;

        using var timeoutSource = timeout.HasValue
            ? new CancellationTokenSource(timeout.Value)
            : null;
        using var linked = timeoutSource is null
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutSource.Token);

        try
        {
            await foreach (var file in EnumerateFilesAsync(path, counters, linked.Token)
                               .ConfigureAwait(false))
            {
                logical += file.Size.LogicalBytes;
                allocated += file.Size.AllocatedBytes;
                fileCount++;

                if (file.LastWriteUtc is { } written && (lastWrite is null || written > lastWrite))
                {
                    lastWrite = written;
                }

                // Her dosyada bildirim UI'ı boğar; 512 dosyada bir yeterli.
                if (progress is not null && (fileCount & 0x1FF) == 0)
                {
                    progress.Report(new ScanProgress(file.FullPath, fileCount, allocated));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Kullanıcı iptali ile hedef timeout'u ayrı durumlar: biri kullanıcının
            // kararı, diğeri ölçüm başarısızlığı.
            status = ct.IsCancellationRequested ? ScanStatus.Cancelled : ScanStatus.TimedOut;
        }

        if (status == ScanStatus.Ok && counters.DeniedPaths > 0)
        {
            status = ScanStatus.PartiallyDenied;
        }

        progress?.Report(new ScanProgress(path, fileCount, allocated));

        return new DirectoryScanSummary(
            path,
            logical,
            allocated,
            fileCount,
            lastWrite,
            status,
            counters.DeniedPaths,
            counters.SkippedReparsePoints);
    }

    /// <summary>
    /// Plan §4: erişim reddi taramayı öldürmemeli, junction'lar izlenmemeli.
    /// </summary>
    private static EnumerationOptions CreateEnumerationOptions() => new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    private IEnumerable<ScannedFile> EnumerateFilesOfDirectory(
        string directory,
        EnumerationOptions options,
        ScanCounters counters,
        CancellationToken ct)
    {
        IEnumerator<FileInfo> enumerator;

        try
        {
            enumerator = new DirectoryInfo(LongPath.Prefix(directory))
                .EnumerateFiles("*", options)
                .GetEnumerator();
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            counters.RecordDenied();
            yield break;
        }

        using (enumerator)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                FileInfo file;

                try
                {
                    if (!enumerator.MoveNext())
                    {
                        break;
                    }

                    file = enumerator.Current;
                }
                catch (Exception exception) when (IsRecoverable(exception))
                {
                    counters.RecordDenied();
                    break;
                }

                var size = _usageReader.Measure(file);
                DateTime? lastWrite;

                try
                {
                    lastWrite = file.LastWriteTimeUtc;
                }
                catch (Exception exception) when (IsRecoverable(exception))
                {
                    lastWrite = null;
                }

                yield return new ScannedFile(LongPath.Strip(file.FullName), size, lastWrite);
            }
        }
    }

    private static IEnumerable<string> EnumerateSubDirectories(
        string directory,
        EnumerationOptions options,
        ScanCounters counters)
    {
        try
        {
            var found = new List<string>();

            foreach (var child in new DirectoryInfo(LongPath.Prefix(directory))
                         .EnumerateDirectories("*", options))
            {
                // EnumerationOptions reparse point'leri atlar; yine de kontrol edilir,
                // çünkü bir junction'ı izlemek profili yok edebilir.
                if (child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    counters.RecordSkippedReparsePoint();
                    continue;
                }

                found.Add(LongPath.Strip(child.FullName));
            }

            return found;
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            counters.RecordDenied();
            return [];
        }
    }

    private static bool IsRecoverable(Exception exception)
        => exception is UnauthorizedAccessException
            or DirectoryNotFoundException
            or FileNotFoundException
            or PathTooLongException
            or IOException;
}

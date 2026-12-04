using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Planning;

/// <summary>
/// Kuralları tarar ve onaya sunulacak planı üretir (plan §4, §7). Hiçbir şey silmez.
/// </summary>
/// <remarks>
/// Plan §4'teki paralellik kuralı: <b>hedef başına paralel, hedef içinde sıralı.</b>
/// 8 hedefi paralel taramak hızlıdır; tek klasörde 100 bin dosyayı paralel taramak
/// diski kilitler. Her hedefin kendi zaman sınırı vardır — yavaş bir hedef (ağ
/// sürücüsü, OneDrive) tüm taramayı askıda bırakmaz.
/// </remarks>
public sealed class PlanBuilder
{
    /// <summary>Hedef başına varsayılan zaman sınırı.</summary>
    public static readonly TimeSpan DefaultTargetTimeout = TimeSpan.FromMinutes(2);

    private readonly DirectoryScanner _scanner;
    private readonly DetectorRegistry _detectors;
    private readonly int _maxParallelTargets;

    /// <param name="scanner">Klasör tarayıcı.</param>
    /// <param name="maxParallelTargets">
    /// Aynı anda taranacak hedef sayısı. Varsayılan, işlemci sayısıyla sınırlı ve en
    /// çok 8: daha fazlası diski kuyruğa sokar, hız kazandırmaz.
    /// </param>
    /// <param name="detectors">
    /// Hedefleri zenginleştiren detector'lar (plan §5); verilmezse
    /// <see cref="DetectorRegistry.Empty"/> — o zaman <c>detector</c> isteyen her
    /// hedef kararsız kalır ve silinmez.
    /// </param>
    public PlanBuilder(
        DirectoryScanner scanner,
        int? maxParallelTargets = null,
        DetectorRegistry? detectors = null)
    {
        ArgumentNullException.ThrowIfNull(scanner);

        if (maxParallelTargets is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxParallelTargets),
                "Paralel hedef sayısı pozitif olmalı.");
        }

        _scanner = scanner;
        _detectors = detectors ?? DetectorRegistry.Empty;
        _maxParallelTargets = maxParallelTargets ?? Math.Clamp(Environment.ProcessorCount, 1, 8);
    }

    /// <summary>
    /// Verilen hedeflerin tamamını kapsayan kural kapsamı üretir. Plan §3: kapsam
    /// dışındaki hiçbir yol silinemez, kullanıcı elle yol giremez.
    /// </summary>
    /// <param name="targets">Kural hedefleri.</param>
    public static IRuleScope CreateScope(IEnumerable<CleanupTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);

        return new RuleScope(targets
            .SelectMany(target => target.Method.AffectedPaths)
            .Where(path => !string.IsNullOrWhiteSpace(path)));
    }

    /// <summary>
    /// Hedefleri tarar ve planı döndürür. İptal edilirse o ana kadar tamamlanan
    /// hedeflerle kısmi plan döner — iş çöpe atılmaz.
    /// </summary>
    /// <param name="ruleSet">Yüklenmiş kurallar.</param>
    /// <param name="progress">İlerleme bildirimi; gerekmiyorsa <c>null</c>.</param>
    /// <param name="targetTimeout">
    /// Hedef başına zaman sınırı; verilmezse <see cref="DefaultTargetTimeout"/>.
    /// </param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<CleanupPlan> BuildAsync(
        RuleSet ruleSet,
        IProgress<PlanProgress>? progress = null,
        TimeSpan? targetTimeout = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ruleSet);

        if (ruleSet.Targets.Count == 0)
        {
            return new CleanupPlan([], ruleSet.Issues, false);
        }

        var timeout = targetTimeout ?? DefaultTargetTimeout;
        var results = new ScannedTarget?[ruleSet.Targets.Count];
        var completed = 0;
        long allocatedSoFar = 0;
        var cancelled = false;

        using var throttle = new SemaphoreSlim(_maxParallelTargets, _maxParallelTargets);

        var tasks = new List<Task>(ruleSet.Targets.Count);

        for (var index = 0; index < ruleSet.Targets.Count; index++)
        {
            var slot = index;
            var target = ruleSet.Targets[slot];

            tasks.Add(Task.Run(async () =>
            {
                await throttle.WaitAsync(ct).ConfigureAwait(false);

                try
                {
                    var scanned = await ScanTargetAsync(target, timeout, ct).ConfigureAwait(false);
                    results[slot] = scanned;

                    // İlerleme bildirimi birden fazla hedef tarafından çağrılır;
                    // sayaçlar bu yüzden atomik güncellenir.
                    var done = Interlocked.Increment(ref completed);
                    var total = Interlocked.Add(ref allocatedSoFar, scanned.AllocatedBytes);

                    progress?.Report(new PlanProgress(
                        done,
                        ruleSet.Targets.Count,
                        target.DisplayName,
                        total));
                }
                finally
                {
                    throttle.Release();
                }
            }, ct));
        }

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // İptal sonucu çöpe atmaz: tamamlanan hedefler planda kalır, kullanıcı
            // kısmi sonucu görür.
            cancelled = true;
        }

        var scannedTargets = results
            .Where(result => result is not null)
            .Select(result => result!)
            .ToArray();

        return new CleanupPlan(scannedTargets, ruleSet.Issues, cancelled);
    }

    private async Task<ScannedTarget> ScanTargetAsync(
        CleanupTarget target,
        TimeSpan timeout,
        CancellationToken ct)
    {
        // Tespit taramadan önce yapılır: araç yoksa veya durumu okunamıyorsa klasörü
        // ölçmenin anlamı yok ve sonuç yanıltıcı olurdu ("0 GB" ≠ "ölçemedim").
        var detection = await _detectors.InspectAsync(target, ct).ConfigureAwait(false);

        if (detection is { Status: DetectionStatus.NotInstalled })
        {
            return Empty(target, ScanStatus.NotFound, detection);
        }

        if (detection is not null && !detection.IsActionable)
        {
            // Tespit başarısız: hedef listelenir (kullanıcı sebebi görsün) ama
            // ölçüm güvenilmez sayılır ve varsayılan seçime girmez. Durum kilitlilikten
            // ayrı: "Docker kapalı" ile "dosya kilitli" farklı eylem gerektirir.
            return Empty(target, ScanStatus.DetectionFailed, detection);
        }

        IReadOnlyList<string> paths = detection is { Items.Count: > 0 }
            // Tek tek onaylanan hedeflerde kazanç, detector'ın bulduğu öğelerin
            // toplamıdır: kökün tamamı silinmeyecek.
            ? [.. detection.Items.Where(item => item.Path is not null).Select(item => item.Path!)]
            : target.Method.AffectedPaths;

        if (paths.Count == 0)
        {
            return detection is { Items.Count: > 0 }
                // Öğeler var ama yolları yok (Docker volume'leri gibi komutla
                // yönetilenler): boyut detector'dan gelir.
                ? FromItems(target, detection)
                // Ölçülecek yolu olmayan hedef (ör. yolu bilinmeyen araç komutu):
                // boyut 0 değil, "bulunamadı" sayılır.
                : Empty(target, ScanStatus.NotFound, detection);
        }

        long logical = 0;
        long allocated = 0;
        var fileCount = 0;
        DateTime? lastWrite = null;
        var denied = 0;
        var skippedLinks = 0;
        var statuses = new List<ScanStatus>(paths.Count);

        // Hedef içinde sıralı: tek klasörde paralellik diski kilitler (plan §4).
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();

            var summary = await ScanPathAsync(path, timeout, ct).ConfigureAwait(false);

            logical += summary.LogicalBytes;
            allocated += summary.AllocatedBytes;
            fileCount += summary.FileCount;
            denied += summary.DeniedPathCount;
            skippedLinks += summary.SkippedReparsePointCount;
            statuses.Add(summary.Status);

            if (summary.LastWriteUtc is { } written && (lastWrite is null || written > lastWrite))
            {
                lastWrite = written;
            }
        }

        return new ScannedTarget(
            target,
            logical,
            allocated,
            fileCount,
            lastWrite,
            CombineStatus(statuses),
            denied,
            skippedLinks,
            detection);
    }

    /// <summary>
    /// Boyutu detector'dan gelen hedef: Docker volume'ü gibi diskte doğrudan yolu
    /// olmayan öğeler. Boyutu bilinmeyen öğe varsa ölçüm güvenilmez sayılır.
    /// </summary>
    private static ScannedTarget FromItems(CleanupTarget target, DetectionResult detection)
    {
        var known = detection.Items.Where(item => item.AllocatedBytes is { } size && size >= 0).ToArray();
        var allocated = known.Sum(item => item.AllocatedBytes!.Value);
        var complete = known.Length == detection.Items.Count;

        return new ScannedTarget(
            target,
            allocated,
            allocated,
            detection.Items.Count,
            detection.Items.Max(item => item.LastUsedUtc),
            // Bir öğenin boyutu bilinmiyorsa toplam da bilinmiyor: "0 B" yazmak
            // kullanıcıya yanlış kazanç vaat eder.
            complete ? ScanStatus.Ok : ScanStatus.PartiallyDenied,
            0,
            0,
            detection);
    }

    private async Task<DirectoryScanSummary> ScanPathAsync(
        string path,
        TimeSpan timeout,
        CancellationToken ct)
    {
        try
        {
            // Dosya yolu da hedef olabilir (DeleteFiles); DirectoryScanner yalnızca
            // klasör tarar, bu yüzden dosya ayrıca ölçülür.
            if (File.Exists(path))
            {
                return MeasureSingleFile(path);
            }

            return await _scanner.ScanAsync(path, progress: null, timeout, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Hedefin kendi zaman aşımı; kullanıcı iptali değil.
            return new DirectoryScanSummary(path, 0, 0, 0, null, ScanStatus.TimedOut, 0, 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Kilitli veya erişilemeyen hedef taramayı durdurmaz; "0 GB" de denmez.
            return new DirectoryScanSummary(path, 0, 0, 0, null, ScanStatus.Locked, 0, 0);
        }
    }

    private static DirectoryScanSummary MeasureSingleFile(string path)
    {
        var info = new FileInfo(LongPath.Prefix(path));
        var size = new Win32DiskUsageReader().Measure(info);

        return new DirectoryScanSummary(
            path,
            size.LogicalBytes,
            size.AllocatedBytes,
            1,
            info.LastWriteTimeUtc,
            ScanStatus.Ok,
            0,
            0);
    }

    private static ScannedTarget Empty(
        CleanupTarget target,
        ScanStatus status,
        DetectionResult? detection = null)
        => new(target, 0, 0, 0, null, status, 0, 0, detection);

    /// <summary>
    /// Birden fazla yolun durumunu tek duruma indirir. En kötü durum kazanır:
    /// "0 GB" ile "ölçemedim" karışmasın diye bir yol ölçülemediyse hedefin tamamı
    /// güvenilmez sayılır. Hepsi yoksa sonuç <see cref="ScanStatus.NotFound"/>.
    /// </summary>
    private static ScanStatus CombineStatus(IReadOnlyList<ScanStatus> statuses)
    {
        if (statuses.Count == 0)
        {
            return ScanStatus.NotFound;
        }

        if (statuses.Contains(ScanStatus.Cancelled))
        {
            return ScanStatus.Cancelled;
        }

        if (statuses.Contains(ScanStatus.DetectionFailed))
        {
            return ScanStatus.DetectionFailed;
        }

        if (statuses.Contains(ScanStatus.TimedOut))
        {
            return ScanStatus.TimedOut;
        }

        if (statuses.Contains(ScanStatus.Locked))
        {
            return ScanStatus.Locked;
        }

        if (statuses.Contains(ScanStatus.PartiallyDenied))
        {
            return ScanStatus.PartiallyDenied;
        }

        return statuses.All(status => status == ScanStatus.NotFound)
            ? ScanStatus.NotFound
            : ScanStatus.Ok;
    }
}

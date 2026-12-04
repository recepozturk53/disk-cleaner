using System.Diagnostics;
using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Yürütmeyi sıraya koyan bileşen (plan §8 "Yürütme sırası").
/// </summary>
/// <remarks>
/// Plan §8'in beş adımı burada uygulanır:
/// <list type="number">
/// <item><b>Preflight:</b> hedef hâlâ var mı, guard hâlâ kabul ediyor mu, kilit var mı.</item>
/// <item><b>Risk sırası:</b> Safe → Moderate → Sensitive. İlk hedefler hızlı kazanç
/// verir; kullanıcı iptal ederse en güvenli iş yapılmış olur.</item>
/// <item><b>Hedef başına try/catch:</b> biri patlarsa diğerleri devam eder.</item>
/// <item><b>Gerçek boş alan:</b> yürütme öncesi/sonrası ölçülür ve ayrı raporlanır.</item>
/// <item><b>Günlük:</b> her hedef sonrası JSONL'e eklenir.</item>
/// </list>
/// <para>
/// ★ Hedefler <b>sıralı</b> yürütülür, taramanın tersine paralel değil. Silme geri
/// alınamaz; paralel silmede iptal anında hangi işin yarım kaldığı belirsizleşir.
/// </para>
/// </remarks>
public sealed class CleanupRunner : ICleanupExecutor
{
    private readonly FileSystemExecutor _fileSystem;
    private readonly ICommandRunner _commands;
    private readonly PreflightChecks _preflight;
    private readonly ExecutionJournal _journal;
    private readonly IFreeSpaceReader _freeSpace;
    private readonly IElevationBroker? _elevation;
    private readonly Func<bool> _isElevated;

    /// <param name="fileSystem">Dosya silen bileşen (guard'ı içinde taşır).</param>
    /// <param name="commands">Araç komutlarını çalıştıran bileşen.</param>
    /// <param name="preflight">Yürütme öncesi kontroller.</param>
    /// <param name="journal">Append-only günlük.</param>
    /// <param name="freeSpace">Gerçek boş alan okuyucu.</param>
    /// <param name="elevation">
    /// Yönetici gerektiren hedefleri devralan bileşen (plan §9, Faz 5). <c>null</c>
    /// ise veya zaten yükseltilmiş çalışıyorsak devretme yapılmaz; ikinci durumda
    /// hedefler bu süreçte doğrudan çalıştırılır.
    /// </param>
    /// <param name="isElevated">
    /// Bu sürecin yönetici olup olmadığını söyleyen çağrı. Yalnızca testler için
    /// vardır: aksi halde yükseltilmiş bir kabukta çalıştırılan test paketi
    /// devretme yolunu hiç görmez ve sonuç makineye göre değişir.
    /// </param>
    public CleanupRunner(
        FileSystemExecutor fileSystem,
        ICommandRunner commands,
        PreflightChecks preflight,
        ExecutionJournal journal,
        IFreeSpaceReader freeSpace,
        IElevationBroker? elevation = null,
        Func<bool>? isElevated = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(preflight);
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(freeSpace);

        _fileSystem = fileSystem;
        _commands = commands;
        _preflight = preflight;
        _journal = journal;
        _freeSpace = freeSpace;
        _elevation = elevation;
        _isElevated = isElevated ?? IsElevated;
    }

    /// <inheritdoc />
    public async Task<ExecutionReport> ExecuteAsync(
        CleanupSelection selection,
        IProgress<ExecutionProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selection);

        // ★ Onay kapısı: onaylanmamış seçim hiçbir koşulda yürütülmez.
        if (!selection.IsApproved)
        {
            throw new InvalidOperationException(
                selection.RejectionReason ?? "Seçim onaylanmadı.");
        }

        var stopwatch = Stopwatch.StartNew();

        // ★ Yükseltme gereken hedefler bu süreçten çıkarılır ve topluca yardımcı
        // sürece devredilir (plan §9). Hedef başına devretmek hedef sayısı kadar UAC
        // istemi açardı; kullanıcı tek izin verir, yardımcı süreç hepsini yapar.
        var delegateElevated = ShouldDelegateElevation();

        IReadOnlyList<ScannedTarget> targets = delegateElevated
            ? [.. selection.Targets.Where(target => !target.Target.RequiresElevation)]
            : selection.Targets;

        var results = new List<TargetExecutionResult>(selection.Targets.Count);
        var cancelled = false;
        long freedSoFar = 0;

        var probePath = targets
            .SelectMany(target => target.Target.Method.AffectedPaths)
            .FirstOrDefault();

        var freeBefore = probePath is null ? null : _freeSpace.TryGetFreeBytes(probePath);

        foreach (var scanned in targets)
        {
            if (ct.IsCancellationRequested)
            {
                cancelled = true;

                // İptal sonrası hedefler "iptal" olarak raporlanır: kullanıcı neyin
                // yapılmadığını da görmeli.
                results.Add(new TargetExecutionResult(
                    scanned.Target,
                    CleanupOutcome.Cancelled,
                    0,
                    0,
                    0,
                    "yürütme iptal edildi"));
                continue;
            }

            var result = await RunTargetAsync(scanned, selection, ct).ConfigureAwait(false);

            results.Add(result);
            freedSoFar += result.FreedBytes;

            // Günlük yazılamazsa yürütme durmaz; hata ExecutionJournal.LastError'da.
            await _journal.AppendAsync(result, CancellationToken.None).ConfigureAwait(false);

            progress?.Report(new ExecutionProgress(
                results.Count,
                targets.Count,
                scanned.Target.DisplayName,
                freedSoFar));
        }

        if (delegateElevated)
        {
            var elevatedResults = await RunElevatedAsync(selection, ct).ConfigureAwait(false);

            foreach (var result in elevatedResults)
            {
                results.Add(result);
                freedSoFar += result.FreedBytes;

                // Yükseltilmiş süreç kendi günlüğünü yazar, ama ana sürecin günlüğü
                // de tam olsun: kullanıcı tek dosyada tüm oturumu görür.
                await _journal.AppendAsync(result, CancellationToken.None).ConfigureAwait(false);
            }

            progress?.Report(new ExecutionProgress(
                results.Count,
                selection.Targets.Count,
                "yönetici hedefleri",
                freedSoFar));
        }

        stopwatch.Stop();

        var freeAfter = probePath is null ? null : _freeSpace.TryGetFreeBytes(probePath);
        var delta = freeBefore is { } before && freeAfter is { } after ? after - before : (long?)null;

        return new ExecutionReport(results, cancelled || ct.IsCancellationRequested, delta, stopwatch.Elapsed);
    }

    private async Task<TargetExecutionResult> RunTargetAsync(
        ScannedTarget scanned,
        CleanupSelection selection,
        CancellationToken ct)
    {
        var target = scanned.Target;
        var lockPolicy = selection.LockPolicy;

        try
        {
            // ★ Detector sonucu silinebilir demiyorsa hedef atlanır (plan §5).
            // "Ölçemedim" asla "silebilirim" sayılmaz; sebebi kullanıcıya yazılır.
            if (scanned.Detection is { IsActionable: false } detection)
            {
                return TargetExecutionResult.Skip(
                    target,
                    detection.Note ?? "tespit doğrulanamadı — hiçbir şey silinmedi");
            }

            var preflight = _preflight.Inspect(target, ct);

            if (preflight.IsFullyBlocked)
            {
                return TargetExecutionResult.Blocked(
                    target,
                    string.Join("; ", preflight.GuardRejections));
            }

            if (!preflight.HasWork)
            {
                return new TargetExecutionResult(target, CleanupOutcome.NotFound, 0, 0, 0);
            }

            if (preflight.IsLocked && lockPolicy == LockPolicy.Skip)
            {
                // ★ Varsayılan davranış: atla. Uygulama süreç öldürmez; kullanıcı
                // kilitleyen sürecin adını, pid'ini ve komut satırını görür.
                return TargetExecutionResult.Skip(
                    target,
                    "kilitli — atlandı · " + string.Join(
                        " · ",
                        preflight.LockingProcesses.Select(process => process.Describe())));
            }

            if (target.RequiresElevation && !_isElevated())
            {
                // Buraya yalnızca devretme yapılamadığında gelinir (yardımcı süreç
                // yok veya broker verilmemiş). Plan §9: uygulama yönetici olarak
                // başlamaz, bu yüzden hedef atlanır — zorlanmaz.
                return TargetExecutionResult.Skip(
                    target,
                    "yönetici yetkisi gerekir; yükseltilmiş yardımcı süreç kullanılamadı");
            }

            // ★ Tek tek onay isteyen hedefte yalnızca onaylanan öğeler silinir
            // (plan §5 Docker volume kuralı). Detector öğe bulamamış olsa bile kökün
            // tamamına uygulanan yönteme düşülmez: "onaylanacak öğe yok" sonucu
            // "o zaman hepsini sil" değildir.
            if (target.ItemizedConsent)
            {
                return await RunApprovedItemsAsync(scanned, selection, preflight, ct)
                    .ConfigureAwait(false);
            }

            return await RunMethodAsync(scanned, target.Method, preflight, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new TargetExecutionResult(
                target,
                CleanupOutcome.Cancelled,
                0,
                0,
                0,
                "yürütme iptal edildi");
        }
        catch (UnsafePathException exception)
        {
            // ★ Guard reddi yutulmaz: hedef silinmedi ve sebebi raporlanır.
            return TargetExecutionResult.Blocked(target, exception.Reason);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or NotSupportedException)
        {
            // Plan §8 adım 3: bir hedef patlarsa diğerleri devam eder.
            return new TargetExecutionResult(
                target,
                CleanupOutcome.Failed,
                0,
                0,
                0,
                exception.Message);
        }
    }

    private async Task<TargetExecutionResult> RunMethodAsync(
        ScannedTarget scanned,
        CleanupMethod method,
        PreflightResult preflight,
        CancellationToken ct)
    {
        var target = scanned.Target;

        switch (method)
        {
            case CleanupMethod.ClearDirectoryContents contents:
                return FromTally(target, _fileSystem.ClearDirectoryContents(contents.Path, ct), preflight);

            case CleanupMethod.DeleteDirectory directory:
                return FromTally(target, _fileSystem.DeleteDirectory(directory.Path, ct), preflight);

            case CleanupMethod.DeleteFiles files:
                return FromTally(target, _fileSystem.DeleteFiles(files.Paths, ct), preflight);

            case CleanupMethod.ItemCommand or CleanupMethod.ItemPaths:
                // ★ Buraya yalnızca kural `itemizedConsent` demeyi atladıysa düşülür.
                // Bu iki yöntem kökü silmez: tek yolu onaylanan öğelerdir, onay yoksa
                // yapılacak iş de yoktur.
                return TargetExecutionResult.Skip(
                    target,
                    scanned.DetectionNote
                    ?? "onaylanacak öğe bulunamadı — toplu silme bu hedefte kullanılmaz");

            case CleanupMethod.KeepVersions versions:
                return RunKeepVersions(scanned, versions, preflight, ct);

            case CleanupMethod.ToolCommand command:
                return await RunToolCommandAsync(scanned, command, preflight, ct).ConfigureAwait(false);

            default:
                return new TargetExecutionResult(
                    target,
                    CleanupOutcome.Failed,
                    0,
                    0,
                    0,
                    $"bilinmeyen temizleme yöntemi: {method.GetType().Name}");
        }
    }

    /// <summary>
    /// Yalnızca kullanıcının tek tek onayladığı alt öğeleri siler (plan §5).
    /// </summary>
    /// <remarks>
    /// <para>
    /// ★ Oturumun dersi: 43 Docker volume'ünden 36'sı "kullanılmıyor" görünüyordu ama
    /// içlerinde gerçek veritabanı verisi vardı. Bu yüzden toplu komut
    /// (<c>docker volume prune</c>) hiç kullanılmaz; onaylanan her öğe ayrı silinir ve
    /// onaylanmayan hiç dokunulmaz.
    /// </para>
    /// <para>
    /// Diskte yolu olan öğeler (system-image, AVD snapshot) guard'dan geçerek silinir.
    /// Yolu olmayan öğeler aracın kendi komutuna aittir; o komut bu sürümde tanımlı
    /// değilse öğe atlanır — tahminle komut üretilmez.
    /// </para>
    /// </remarks>
    private async Task<TargetExecutionResult> RunApprovedItemsAsync(
        ScannedTarget scanned,
        CleanupSelection selection,
        PreflightResult preflight,
        CancellationToken ct)
    {
        var target = scanned.Target;
        var approved = selection.ApprovedItemsFor(scanned);

        if (approved.Count == 0)
        {
            return TargetExecutionResult.Skip(target, "hiçbir öğe onaylanmadı");
        }

        var tally = new DeletionTally();
        var deleted = 0;
        var skipped = new List<string>();

        foreach (var item in scanned.Items.Where(item => approved.Contains(item.Id)))
        {
            ct.ThrowIfCancellationRequested();

            if (target.Method is CleanupMethod.ItemCommand itemCommand)
            {
                // Araç komutu elle silmeye tercih edilir (plan §8) ve her öğe için
                // ayrı çalışır: toplu prune hiç kullanılmaz.
                var command = await _commands
                    .RunAsync(itemCommand.Exe, itemCommand.BuildArguments(item.Id), timeout: null, ct)
                    .ConfigureAwait(false);

                if (command.Succeeded)
                {
                    // Kazanç detector'ın ölçtüğü boyuttan gelir; komut bayt söylemez.
                    // Ölçülemediyse 0 eklenir, ama sayı yine de raporlanır.
                    tally.RecordDeleted(item.AllocatedBytes ?? 0);
                    deleted++;
                }
                else
                {
                    tally.RecordFailed($"{item.DisplayName}: {command.Message ?? "komut başarısız"}");
                }

                continue;
            }

            if (item.Path is not { Length: > 0 } path)
            {
                // Yolu da komutu da olmayan öğe: tahminle silinmez.
                skipped.Add(item.DisplayName);
                continue;
            }

            tally.Absorb(_fileSystem.DeleteDirectory(path, ct));
            deleted++;
        }

        var result = FromTally(target, tally, preflight);
        var details = new List<string>();

        if (result.Detail is { } existing)
        {
            details.Add(existing);
        }

        details.Add($"onaylanan {approved.Count} öğeden {deleted} tanesi silindi");

        if (skipped.Count > 0)
        {
            details.Add(
                $"{skipped.Count} öğe atlandı ({string.Join(", ", skipped)}): ne diskte "
                + "yolu ne de öğe başına silme komutu var, tahminle silinmez");
        }

        return result with { Detail = string.Join(" · ", details) };
    }

    /// <summary>
    /// Kullanılmayan sürümleri siler, kullanımda olanları korur (plan §5).
    /// </summary>
    /// <remarks>
    /// ★ Korunacak küme detector'dan gelir, sürüm numarasından türetilmez: oturumda
    /// RN 0.83 NDK 27.1 gerektiriyordu, en yeni kurulu sürüm 28.2'ydi. Küme boşsa
    /// hiçbir sürüm silinmez — boş küme "hepsini sil" demek değildir
    /// (<see cref="FileSystemExecutor.DeleteVersionsExcept"/> da bunu ayrıca reddeder).
    /// </remarks>
    private TargetExecutionResult RunKeepVersions(
        ScannedTarget scanned,
        CleanupMethod.KeepVersions method,
        PreflightResult preflight,
        CancellationToken ct)
    {
        var keep = scanned.Detection?.KeepVersions;

        if (keep is null || keep.Count == 0)
        {
            return TargetExecutionResult.Skip(
                scanned.Target,
                scanned.Detection?.Note
                ?? "hangi sürümün kullanıldığı tespit edilemedi — hiçbir sürüm silinmedi");
        }

        var tally = _fileSystem.DeleteVersionsExcept(method.RootPath, keep, ct);
        var result = FromTally(scanned.Target, tally, preflight);

        // Hangi sürümün korunduğu rapora ve günlüğe girer: kullanıcı silinmeyeni de
        // görmeli.
        var kept = "korunan sürümler: " + string.Join(", ", keep.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));

        return result with
        {
            Detail = result.Detail is null ? kept : $"{result.Detail} · {kept}"
        };
    }

    private async Task<TargetExecutionResult> RunToolCommandAsync(
        ScannedTarget scanned,
        CleanupMethod.ToolCommand command,
        PreflightResult preflight,
        CancellationToken ct)
    {
        var target = scanned.Target;

        // Ölçüm komuttan ÖNCE yapılır: komut ne kadar sildiğini bayt olarak söylemez.
        var before = MeasureAllocated(command.MeasuredPath);

        var result = await _commands
            .RunAsync(command.Exe, command.Arguments, timeout: null, ct)
            .ConfigureAwait(false);

        if (result.Succeeded)
        {
            var after = MeasureAllocated(command.MeasuredPath);
            var freed = before is { } b && after is { } a && b > a ? b - a : 0;

            return new TargetExecutionResult(
                target,
                CleanupOutcome.Succeeded,
                freed,
                0,
                0,
                result.Message);
        }

        if (command.Fallback is null)
        {
            // Fallback yoksa hedef atlanır: elle silmek aracın iç durumunu bozabilir
            // ve kural bunu bilinçli olarak yasaklamış olabilir.
            return new TargetExecutionResult(
                target,
                CleanupOutcome.Failed,
                0,
                0,
                0,
                $"araç komutu başarısız ({result.ExitCode}): {result.Message}");
        }

        // Plan §8: komut başarısız olursa fallback olarak klasör içeriği silinir.
        // Kullanıcıya bildirilir, çünkü aracın iç indeksi güncellenmemiş olabilir.
        var fallback = await RunMethodAsync(scanned, command.Fallback, preflight, ct).ConfigureAwait(false);

        return fallback with
        {
            UsedFallback = true,
            Detail = $"araç komutu başarısız ({result.ExitCode}): {result.Message}"
                + (fallback.Detail is null ? string.Empty : $" · {fallback.Detail}")
        };
    }

    private static TargetExecutionResult FromTally(
        CleanupTarget target,
        DeletionTally tally,
        PreflightResult preflight)
    {
        var outcome = tally.ToOutcome();

        // Guard bazı yolları reddettiyse sonuç "tamamen başarılı" sayılamaz: hedefin
        // bir kısmına hiç dokunulmadı.
        if (preflight.GuardRejections.Count > 0 && outcome == CleanupOutcome.Succeeded)
        {
            outcome = tally.DeletedFiles > 0
                ? CleanupOutcome.PartiallySucceeded
                : CleanupOutcome.BlockedByGuard;
        }

        var details = new List<string>();

        if (preflight.GuardRejections.Count > 0)
        {
            details.Add("guard reddi: " + string.Join("; ", preflight.GuardRejections));
        }

        if (tally.FirstError is { } error)
        {
            details.Add(tally.FailedFiles > 1
                ? $"{tally.FailedFiles} yol silinemedi, ilki: {error}"
                : error);
        }

        return new TargetExecutionResult(
            target,
            outcome,
            tally.FreedBytes,
            tally.DeletedFiles,
            tally.FailedFiles,
            details.Count == 0 ? null : string.Join(" · ", details));
    }

    private static long? MeasureAllocated(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return null;
        }

        try
        {
            long total = 0;

            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                total += new Scanning.Win32DiskUsageReader().Measure(file).AllocatedBytes;
            }

            return total;
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or ArgumentException)
        {
            // Ölçülemezse kazanç 0 raporlanmaz, bilinmiyor sayılır.
            return null;
        }
    }

    /// <summary>
    /// Yükseltme devretmesi yapılmalı mı: broker var, kullanılabilir ve bu süreç
    /// zaten yönetici değil. Zaten yükseltilmişsek ikinci bir süreç başlatmanın
    /// anlamı yok — hedefler burada çalışır.
    /// </summary>
    private bool ShouldDelegateElevation() =>
        _elevation is { IsAvailable: true } && !_isElevated();

    private async Task<IReadOnlyList<TargetExecutionResult>> RunElevatedAsync(
        CleanupSelection selection,
        CancellationToken ct)
    {
        var requested = selection.ElevationRequired.ToArray();

        if (requested.Length == 0 || _elevation is null)
        {
            return [];
        }

        var response = await _elevation.RunElevatedAsync(selection, ct).ConfigureAwait(false);

        if (response.Status is ElevationStatus.Completed or ElevationStatus.Cancelled
            && response.Results.Count > 0)
        {
            var byId = requested.ToDictionary(
                scanned => scanned.Target.Id,
                scanned => scanned.Target,
                StringComparer.Ordinal);

            // Yardımcı sürecin bildirdiği her sonuç ana rapora taşınır. Tanımadığımız
            // id gelirse yok sayılır: ana rapor yalnızca istediğimiz hedefleri içerir.
            return
            [
                .. response.Results
                    .Where(result => byId.ContainsKey(result.TargetId))
                    .Select(result => new TargetExecutionResult(
                        byId[result.TargetId],
                        result.Outcome,
                        result.FreedBytes,
                        result.DeletedFileCount,
                        result.FailedFileCount,
                        result.Detail,
                        UsedFallback: false))
            ];
        }

        // ★ Devretme olmadıysa hedefler "atlandı" olarak raporlanır, "0 bayt
        // kazanıldı" olarak değil. UAC reddi de bir sonuçtur ve kullanıcıya yazılır.
        var reason = response.Message ?? DescribeElevationStatus(response.Status);

        return [.. requested.Select(scanned => TargetExecutionResult.Skip(scanned.Target, reason))];
    }

    private static string DescribeElevationStatus(ElevationStatus status) => status switch
    {
        ElevationStatus.DeclinedByUser => "yönetici izni verilmedi — hedef atlandı",
        ElevationStatus.Rejected => "yükseltilmiş süreç isteği reddetti",
        ElevationStatus.Cancelled => "yükseltilmiş yürütme iptal edildi",
        ElevationStatus.Unavailable => "yükseltme bu makinede kullanılamıyor",
        _ => "yükseltilmiş yürütme sonucu bilinmiyor — günlüğe bakın"
    };

    private static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();

            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException
                                              or System.Security.SecurityException)
        {
            return false;
        }
    }
}

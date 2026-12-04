using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Safety;

/// <summary>
/// Yürütmeden hemen önceki kontroller (plan §8 adım 1): hedefler hâlâ var mı, guard
/// onları hâlâ kabul ediyor mu, kilitleyen süreç var mı.
/// </summary>
/// <remarks>
/// Tarama ile yürütme arasında dakikalar geçebilir. Kullanıcı bu arada derleme
/// yapmış, araç çalıştırmış olabilir: planı taze bilgiyle doğrulamadan silmeye
/// başlamak, kullanıcının o anda kullandığı dosyaları silmek anlamına gelir.
/// </remarks>
public sealed class PreflightChecks
{
    private readonly PathGuard _guard;
    private readonly ILockDetector _lockDetector;

    /// <param name="guard">★ Silme izni veren guard.</param>
    /// <param name="lockDetector">Kilit tespiti.</param>
    public PreflightChecks(PathGuard guard, ILockDetector lockDetector)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(lockDetector);

        _guard = guard;
        _lockDetector = lockDetector;
    }

    /// <summary>
    /// Tek hedefi denetler. Sonuç yürütmeyi engellemez; yürütücü buna göre karar verir.
    /// </summary>
    /// <param name="target">Denetlenecek hedef.</param>
    /// <param name="ct">İptal belirteci.</param>
    public PreflightResult Inspect(CleanupTarget target, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var paths = target.Method.AffectedPaths;
        var rejections = new List<string>();
        var existing = new List<string>();

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();

            // ★ Guard kararı yürütmeden hemen önce yeniden sorulur: yol tarama
            // sonrasında junction'a dönüşmüş olabilir.
            if (!_guard.IsDeletable(path, out var reason))
            {
                rejections.Add($"{path}: {reason}");
                continue;
            }

            if (Directory.Exists(path) || File.Exists(path))
            {
                existing.Add(path);
            }
        }

        // Komutla çalışan hedeflerin ölçülecek yolu olmasa da komutu
        // çalıştırılabilir; "yol yok" bu durumda "yapılacak iş yok" demez.
        // ItemCommand da buraya girer: onaylanan öğeler diskte değil aracın
        // kendi deposunda (Docker volume'ü) durur.
        var isCommand = target.Method is CleanupMethod.ToolCommand or CleanupMethod.ItemCommand;

        var lockingProcesses = existing.Count == 0
            ? []
            : _lockDetector.GetLockingProcesses(CollectLockProbePaths(existing), ct);

        return new PreflightResult(rejections, existing, lockingProcesses, isCommand);
    }

    /// <summary>
    /// Seçimin tamamını denetler. Döndürülen sözlük hedef kimliğine göre anahtarlanır.
    /// </summary>
    /// <param name="selection">Kullanıcı seçimi.</param>
    /// <param name="ct">İptal belirteci.</param>
    public IReadOnlyDictionary<string, PreflightResult> Inspect(
        CleanupSelection selection,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selection);

        var results = new Dictionary<string, PreflightResult>(StringComparer.Ordinal);

        foreach (var scanned in selection.Targets)
        {
            results[scanned.Target.Id] = Inspect(scanned.Target, ct);
        }

        return results;
    }

    /// <summary>
    /// Restart Manager'a kaydedilecek örnek yollar. Klasörün kendisi kilit bilgisi
    /// vermez; içindeki dosyalar verir. Tüm ağacı kaydetmek yavaş olduğu için her
    /// hedeften sınırlı sayıda dosya örneklenir.
    /// </summary>
    private static IReadOnlyList<string> CollectLockProbePaths(IReadOnlyList<string> paths)
    {
        var probes = new List<string>();

        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                probes.Add(path);
                continue;
            }

            try
            {
                probes.AddRange(Directory
                    .EnumerateFiles(path, "*", new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = true,
                        AttributesToSkip = FileAttributes.ReparsePoint
                    })
                    .Take(RestartManagerLockDetector.MaxRegisteredPaths));
            }
            catch (Exception exception) when (exception is IOException
                                                  or UnauthorizedAccessException
                                                  or ArgumentException)
            {
                // Kilit tespiti bir kolaylık; okunamazsa sessizce atlanır.
            }
        }

        return probes;
    }
}

/// <summary>
/// Tek hedefin preflight sonucu.
/// </summary>
/// <param name="GuardRejections">
/// ★ Guard'ın reddettiği yollar ve sebepleri. Boş değilse o yollar silinmez.
/// </param>
/// <param name="ExistingPaths">Yürütme anında gerçekten var olan yollar.</param>
/// <param name="LockingProcesses">Hedefi kilitleyen süreçler; yoksa boş.</param>
/// <param name="IsToolCommand">
/// Hedef aracın kendi komutuyla mı temizleniyor (<c>ToolCommand</c> veya
/// <c>ItemCommand</c>)? Komut, ölçülecek yolu olmasa da çalıştırılabilir.
/// </param>
public sealed record PreflightResult(
    IReadOnlyList<string> GuardRejections,
    IReadOnlyList<string> ExistingPaths,
    IReadOnlyList<LockingProcess> LockingProcesses,
    bool IsToolCommand)
{
    /// <summary>Hedefi kilitleyen süreç var mı? UI kullanıcıya seçenek sunar.</summary>
    public bool IsLocked => LockingProcesses.Count > 0;

    /// <summary>
    /// Yürütülecek bir iş kaldı mı? Var olan yol yoksa ve hedef araç komutu değilse
    /// sonuç <see cref="CleanupOutcome.NotFound"/> olur.
    /// </summary>
    public bool HasWork => ExistingPaths.Count > 0 || IsToolCommand;

    /// <summary>Guard tüm yolları reddetti mi?</summary>
    public bool IsFullyBlocked => GuardRejections.Count > 0 && ExistingPaths.Count == 0;
}

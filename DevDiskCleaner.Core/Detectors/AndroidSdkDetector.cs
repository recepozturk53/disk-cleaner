using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Android SDK hedeflerini zenginleştirir: hangi NDK sürümü kullanımda, hangi
/// system-image hiçbir AVD'ye bağlı değil, hangi AVD snapshot'ı silinebilir (plan §5).
/// </summary>
/// <remarks>
/// <para>
/// ★ Bu detector'ın üç kuralı, oturumda bir şey ters gittiği için yazıldı:
/// </para>
/// <list type="bullet">
/// <item><b>NDK:</b> "en yeni sürümü tut" heuristiği kullanılmaz. RN 0.83 NDK 27.1
/// gerektiriyordu, en yeni kurulu sürüm 28.2'ydi; en yeniyi tutmak build'i kırar
/// (kabul kriteri 6). Korunacak sürüm projelerden türetilir, hiç türetilemezse
/// <b>hiçbir sürüm silinmez</b>.</item>
/// <item><b>system-image:</b> her AVD'nin <c>config.ini</c>'si okunur; bir AVD'nin
/// config'i okunamıyorsa hangi imajı kullandığı bilinmez, bu yüzden hedef kararsız
/// kalır. Varyant adı tam eşleşir (<c>google_apis</c> ≠ <c>google_apis_playstore</c>).</item>
/// <item><b>AVD snapshot:</b> yalnızca <c>snapshots</c> klasörü önerilir;
/// <c>userdata-qemu.img.qcow2</c> asla (kullanıcı verisi).</item>
/// </list>
/// <para>
/// Hangi hedefin hangi bilgiyle zenginleştirileceği <see cref="CleanupTarget.Id"/>
/// son ekinden anlaşılır: <c>…ndk</c>, <c>…system-images</c>, <c>…avd.snapshots</c>.
/// </para>
/// </remarks>
public sealed class AndroidSdkDetector : IToolDetector
{
    /// <summary>Kural dosyasındaki <c>detector</c> değeri.</summary>
    public const string DetectorName = "AndroidSdk";

    private readonly AndroidProjectScanner _projects;
    private readonly AvdInventory _avds;
    private readonly IReadOnlyList<string> _projectRoots;
    private readonly string _avdRoot;

    /// <param name="projectRoots">
    /// NDK gereksinimi aranacak kökler (kullanıcının proje klasörleri). Boş
    /// bırakılırsa gereksinim türetilemez ve NDK hedefi kararsız kalır — bu
    /// bilinçlidir: nerede proje olduğunu bilmeden sürüm silinmez.
    /// </param>
    /// <param name="avdRoot">
    /// AVD klasörü; verilmezse <c>%USERPROFILE%\.android\avd</c>.
    /// </param>
    /// <param name="projects">Proje tarayıcı; verilmezse varsayılan.</param>
    /// <param name="avds">AVD okuyucu; verilmezse varsayılan.</param>
    public AndroidSdkDetector(
        IEnumerable<string>? projectRoots = null,
        string? avdRoot = null,
        AndroidProjectScanner? projects = null,
        AvdInventory? avds = null)
    {
        _projectRoots = projectRoots is null ? [] : [.. projectRoots];
        _avdRoot = string.IsNullOrWhiteSpace(avdRoot) ? DefaultAvdRoot() : avdRoot;
        _projects = projects ?? new AndroidProjectScanner();
        _avds = avds ?? new AvdInventory();
    }

    /// <inheritdoc />
    public string Name => DetectorName;

    /// <summary>Varsayılan AVD klasörü.</summary>
    public static string DefaultAvdRoot() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".android",
        "avd");

    /// <inheritdoc />
    public Task<DetectionResult> DetectAsync(CleanupTarget target, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var id = target.Id;

        if (id.EndsWith("ndk", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(DetectNdk(target, ct));
        }

        if (id.Contains("system-image", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(DetectSystemImages(target, ct));
        }

        if (id.Contains("snapshot", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(DetectSnapshots(ct));
        }

        // Tanımadığı hedefi "silinebilir" ilan etmez: hedef sahibinin kuralı
        // detector'dan bir şey bekliyorsa ve detector onu tanımıyorsa, bu bir
        // yapılandırma hatasıdır ve silme ile sonuçlanmamalı.
        return Task.FromResult(DetectionResult.Inconclusive(
            $"'{DetectorName}' detector'ı '{id}' hedefini tanımıyor — hiçbir şey silinmedi"));
    }

    private DetectionResult DetectNdk(CleanupTarget target, CancellationToken ct)
    {
        if (target.Method is not CleanupMethod.KeepVersions keep)
        {
            return DetectionResult.Inconclusive(
                "NDK hedefi KeepVersions yöntemi kullanmalı — hiçbir sürüm silinmedi");
        }

        if (!Directory.Exists(keep.RootPath))
        {
            return DetectionResult.NotInstalled("Android NDK klasörü yok.");
        }

        var installed = ListChildNames(keep.RootPath);

        if (installed.Count == 0)
        {
            return DetectionResult.NotInstalled("Kurulu NDK sürümü yok.");
        }

        if (_projectRoots.Count == 0)
        {
            return DetectionResult.Inconclusive(
                "Hangi NDK sürümünün kullanıldığı projelerden türetilemedi (proje klasörü "
                + "tanımlı değil). Yanlış sürümü silmek build'i kırar; hiçbir sürüm silinmedi.");
        }

        var requirements = _projects.FindRequirements(_projectRoots, ct: ct);

        if (requirements.Count == 0)
        {
            return DetectionResult.Inconclusive(
                "Proje klasörlerinde NDK gereksinimi bulunamadı. \"En yeni sürümü tut\" "
                + "varsayımı yapılmaz; hiçbir sürüm silinmedi.");
        }

        // ★ Birden fazla projenin gereksinimi toplanır: birleşim korunur.
        var required = requirements
            .Select(requirement => requirement.NdkVersion)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = required
            .Where(version => !installed.Contains(version))
            .OrderBy(version => version, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (missing.Length > 0)
        {
            // Gereken sürüm kurulu değil: ya tespit yanlış, ya kurulum eksik. İki
            // durumda da başka bir sürümü silmek riskli.
            return DetectionResult.Inconclusive(
                $"Projeler NDK {string.Join(", ", missing)} gerektiriyor ama bu sürüm kurulu "
                + "değil. Tespit doğrulanamadığı için hiçbir sürüm silinmedi.");
        }

        var note = "Korunan: " + string.Join(" · ", requirements.Select(item => item.Source));
        var removable = installed.Count - required.Count;

        return DetectionResult.WithKeep(
            required,
            removable > 0
                ? $"{note} · silinebilir sürüm sayısı: {removable}"
                : $"{note} · silinebilir sürüm yok");
    }

    private DetectionResult DetectSystemImages(CleanupTarget target, CancellationToken ct)
    {
        var root = target.Method.AffectedPaths.FirstOrDefault();

        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return DetectionResult.NotInstalled("system-images klasörü yok.");
        }

        var avds = _avds.ReadAvds(_avdRoot, ct);

        if (avds.Count == 0)
        {
            // AVD yoksa "hiçbir imaj kullanılmıyor" sonucu teknik olarak doğru, ama
            // AVD klasörünü okuyamamış da olabiliriz. İkisi ayırt edilemediği için
            // toplu silme önerilmez.
            return DetectionResult.Inconclusive(
                $"Hiç AVD bulunamadı ({_avdRoot}). Hangi imajın kullanıldığı "
                + "doğrulanamadığı için hiçbir imaj silinmedi.");
        }

        var unknown = avds.Where(avd => avd.SystemImageReference is null).ToArray();

        if (unknown.Length > 0)
        {
            // ★ config.ini okunamayan bir AVD varsa onun imajını "kullanılmıyor"
            // sanıp silmek emülatörü bozar.
            return DetectionResult.Inconclusive(
                $"{unknown.Length} AVD'nin config.ini'si okunamadı "
                + $"({string.Join(", ", unknown.Select(avd => avd.Name))}); hangi imajı "
                + "kullandıkları bilinmiyor, hiçbir imaj silinmedi.");
        }

        var inUse = avds
            .Select(avd => avd.SystemImageReference!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var items = new List<DetectedItem>();

        foreach (var (reference, path) in EnumerateInstalledImages(root, ct))
        {
            // ★ Tam eşleşme: google_apis ile google_apis_playstore ayrı imajlar.
            if (inUse.Contains(reference))
            {
                continue;
            }

            items.Add(new DetectedItem(
                reference,
                reference.Replace('/', ' '),
                DirectorySizeProbe.TryMeasure(path, ct),
                TryGetLastWrite(path),
                path,
                "Hiçbir AVD bu imajı kullanmıyor."));
        }

        var usedList = string.Join(", ", inUse.OrderBy(item => item, StringComparer.OrdinalIgnoreCase));

        return DetectionResult.WithItems(
            items,
            items.Count == 0
                ? $"Kurulu imajların hepsi kullanımda ({usedList})."
                : $"Kullanımda: {usedList}. Kullanılmayan {items.Count} imaj tek tek onaylanır.");
    }

    private DetectionResult DetectSnapshots(CancellationToken ct)
    {
        var avds = _avds.ReadAvds(_avdRoot, ct);

        if (avds.Count == 0)
        {
            return DetectionResult.NotInstalled($"Hiç AVD yok ({_avdRoot}).");
        }

        var items = new List<DetectedItem>();

        foreach (var avd in avds)
        {
            ct.ThrowIfCancellationRequested();

            var snapshots = Path.Combine(avd.Directory, "snapshots");

            if (!Directory.Exists(snapshots))
            {
                continue;
            }

            foreach (var snapshot in ListChildPaths(snapshots))
            {
                items.Add(new DetectedItem(
                    $"{avd.Name}/{Path.GetFileName(snapshot)}",
                    $"{avd.Name} — {Path.GetFileName(snapshot)}",
                    DirectorySizeProbe.TryMeasure(snapshot, ct),
                    TryGetLastWrite(snapshot),
                    snapshot,
                    "Emülatör bir sonraki açılışta cold boot yapar; emülatör içindeki "
                    + "kullanıcı verisi (userdata-qemu) bu işlemden etkilenmez."));
            }
        }

        return DetectionResult.WithItems(
            items,
            items.Count == 0
                ? "Silinebilir snapshot yok."
                : $"{items.Count} snapshot bulundu. ★ userdata-qemu.img.qcow2 "
                + "(emülatör içindeki veriniz) listeye hiç alınmaz.");
    }

    private static IEnumerable<(string Reference, string Path)> EnumerateInstalledImages(
        string root,
        CancellationToken ct)
    {
        // system-images\<api>\<variant>\<abi> — imaj kimliği üç seviyedir, bu yüzden
        // yalnızca ABI klasörleri öğe sayılır. Daha üst seviyeyi silmek kullanımda
        // olan bir kardeş varyantı da silerdi.
        foreach (var api in ListChildPaths(root))
        {
            foreach (var variant in ListChildPaths(api))
            {
                foreach (var abi in ListChildPaths(variant))
                {
                    ct.ThrowIfCancellationRequested();

                    var reference = string.Join(
                        '/',
                        Path.GetFileName(api),
                        Path.GetFileName(variant),
                        Path.GetFileName(abi));

                    yield return (AvdInventory.NormalizeImageReference(reference), abi);
                }
            }
        }
    }

    private static IReadOnlySet<string> ListChildNames(string path)
        => ListChildPaths(path)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<string> ListChildPaths(string path)
    {
        try
        {
            return
            [
                .. Directory.EnumerateDirectories(path, "*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = false,
                    AttributesToSkip = FileAttributes.ReparsePoint
                })
            ];
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static DateTime? TryGetLastWrite(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : null;
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

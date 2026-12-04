using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// Kural dosyasındaki <c>detector</c> adını detector'a bağlar ve hedefi inceler
/// (plan §5, §6).
/// </summary>
/// <remarks>
/// <para>
/// ★ Tanınmayan detector adı hedefi <b>silinebilir yapmaz</b>. Kural "bu hedefi
/// silmeden önce şunu tespit et" diyorsa ve o tespit yapılamıyorsa, hedef
/// <see cref="DetectionStatus.Inconclusive"/> olur ve atlanır. Alternatifi —
/// "detector yok, o zaman doğrudan sil" — kuralın güvenlik amacını tersine çevirirdi.
/// </para>
/// <para>
/// Detector'ı olmayan hedefler (<see cref="CleanupTarget.Detector"/> <c>null</c>)
/// Faz 2-3'teki gibi davranır: tespit gerekmez, hedef doğrudan taranır ve silinir.
/// </para>
/// <para>
/// Bir detector istisna fırlatırsa hedef atlanır ve sebebi bildirilir; tek bir
/// detector'ın hatası taramayı durdurmaz (plan §4).
/// </para>
/// </remarks>
public sealed class DetectorRegistry
{
    private readonly Dictionary<string, IToolDetector> _detectors;

    /// <param name="detectors">Kullanılabilir detector'lar.</param>
    public DetectorRegistry(IEnumerable<IToolDetector> detectors)
    {
        ArgumentNullException.ThrowIfNull(detectors);

        _detectors = detectors.ToDictionary(
            detector => detector.Name,
            detector => detector,
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Hiç detector içermeyen kayıt: detector isteyen her hedef atlanır.</summary>
    public static DetectorRegistry Empty { get; } = new([]);

    /// <summary>
    /// Varsayılan detector kümesi.
    /// </summary>
    /// <param name="commands">
    /// Docker gibi araçlara komut soran çalıştırıcı; verilmezse gerçek
    /// <see cref="CommandExecutor"/>.
    /// </param>
    /// <param name="projectRoots">
    /// NDK gereksinimi aranacak proje kökleri. Boşsa NDK hedefi kararsız kalır ve
    /// hiçbir sürüm silinmez — bu bilinçli: nerede proje olduğunu bilmeden sürüm
    /// silinmez.
    /// </param>
    public static DetectorRegistry CreateDefault(
        ICommandRunner? commands = null,
        IEnumerable<string>? projectRoots = null)
    {
        var runner = commands ?? new CommandExecutor();

        return new DetectorRegistry(
        [
            new AndroidSdkDetector(projectRoots ?? DefaultProjectRoots()),
            new DockerDetector(runner),
            new ToolPresenceDetector("PythonToolchain"),
            new ToolPresenceDetector("NodeToolchain"),
            new ToolPresenceDetector("Ide"),
            new ToolPresenceDetector("Browser"),
            new ToolPresenceDetector("GenericCache")
        ]);
    }

    /// <summary>
    /// Proje gereksinimi aranacak varsayılan kök: kullanıcı profili.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Plan proje klasörünün nerede olduğunu söylemiyor; makineye göre değişir.
    /// Arama <see cref="AndroidProjectScanner.DefaultMaxDepth"/> ile sınırlı ve
    /// <c>android</c> klasörü görülünce o dalın içine inilmez, bu yüzden
    /// <c>node_modules</c> ağaçları taranmaz.
    /// </para>
    /// <para>
    /// Sürücü kökleri bilinçli olarak <b>eklenmez</b>: <c>C:\</c>'den sığ da olsa
    /// arama yapmak binlerce klasör demek ve tarama süresi plan §2'nin performans
    /// uyarısına girer. Kullanıcı projesini profil dışında tutuyorsa gereksinim
    /// bulunamaz ve <b>hiçbir NDK sürümü silinmez</b> (kabul kriteri 6) — yanlış
    /// sürümü silmek yerine hiç silmemek tercih edilir. Kök listesi çağırana açık:
    /// CLI <c>--projects</c> ile, UI ayarlardan (Faz 5) verebilir.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> DefaultProjectRoots()
        => [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)];

    /// <summary>Adı verilen detector; yoksa <c>null</c>.</summary>
    /// <param name="name">Detector adı.</param>
    public IToolDetector? Find(string? name)
        => string.IsNullOrWhiteSpace(name) ? null : _detectors.GetValueOrDefault(name);

    /// <summary>
    /// Hedefi inceler. Hedef detector istemiyorsa <c>null</c> döner: tespit gerekmez.
    /// </summary>
    /// <param name="target">İncelenecek hedef.</param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<DetectionResult?> InspectAsync(
        CleanupTarget target,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (string.IsNullOrWhiteSpace(target.Detector))
        {
            return null;
        }

        var detector = Find(target.Detector);

        if (detector is null)
        {
            // ★ Tanınmayan ad "detector gerekmiyor" demek değil.
            return DetectionResult.Inconclusive(
                $"'{target.Detector}' detector'ı bu sürümde yok — hedefin güvenli olup "
                + "olmadığı doğrulanamadı, hiçbir şey silinmedi.");
        }

        try
        {
            return await detector.DetectAsync(target, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Detector'ın hatası taramayı durdurmaz, ama hedefi de serbest bırakmaz.
            return DetectionResult.Unavailable(
                $"'{detector.Name}' tespiti başarısız oldu ({exception.GetType().Name}: "
                + $"{exception.Message}) — hiçbir şey silinmedi.");
        }
    }
}

using System.Diagnostics;
using DevDiskCleaner.Cli;
using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Reporting;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Settings;
using DevDiskCleaner.Core.Scanning;
using DevDiskCleaner.Core.Updates;

// Faz 6: varsayılan davranış hâlâ dry-run. Silme YALNIZCA --execute ile ve yalnızca
// Safe hedeflerde yapılır; hassas hedef için ek olarak --yes-sensitive gerekir.
// Yönetici hedefleri ayrı yükseltilmiş süreçte çalışır ve yalnızca --elevate ile.

if (args.Any(argument => argument is "-h" or "--help" or "/?"))
{
    Console.WriteLine("""
        DevDiskCleaner — tarayıcı ve temizleyici (Faz 6)

        Kullanım:
          ddc [--rules <dosya>] [--timeout <saniye>] [--report <dosya>]
          ddc --paths <klasör> [<klasör> ...] [--timeout <saniye>]
          ddc --execute [--yes-sensitive] [--elevate] [--proceed-locked]
          ddc [--projects <klasör> ...]
          ddc --check-rule-updates

        Varsayılan olarak gömülü kurallar + %APPDATA%\DevDiskCleaner\rules.json
        yüklenir, hedefler taranır ve kategori bazında raporlanır. HİÇBİR ŞEY SİLİNMEZ.
        --paths verilirse kural yerine o klasörler taranır (Faz 1 davranışı).

        --execute: varsayılan işaretli hedefleri siler. Hassas hedefler varsayılan
          işaretli gelmez; onları da silmek için --yes-sensitive gerekir.
        --proceed-locked: kilitli hedeflerde atlamak yerine dener. Süreç öldürülmez.
        --projects: Android NDK gereksiniminin aranacağı proje kökleri. Verilmezse
          kullanıcı profili taranır. Gereksinim bulunamazsa HİÇBİR NDK sürümü
          silinmez — "en yeni sürümü tut" varsayımı yapılmaz.

        --report <dosya>: raporu dosyaya da yazar (dry-run modunda dry-run raporu,
          --execute ile sonuç raporu). Biçim uzantıdan türetilir: .json, .md, .txt.
        --report-format <txt|md|json>: biçimi açıkça belirler.
        --elevate: yönetici gerektiren hedefleri ayrı yükseltilmiş yardımcı sürece
          devreder (UAC istemi çıkar). Verilmezse o hedefler atlanır; uygulama
          kendini asla sessizce yükseltmez.

        --check-rule-updates: imzalı kural kanalını yoklar (adres ayarlardan okunur).
          Yalnızca imzası doğrulanan belge kabul edilir; doğrulanamazsa gömülü
          kurallar olduğu gibi kalır. Ağa yalnızca bu seçenekle veya ayarda açıkça
          izin verildiğinde çıkılır.

        Silme geri alınamaz; geri dönüşüm kutusuna taşınmaz. İptal için Ctrl+C.
        """);
    return 0;
}

string? rulesPath = null;
TimeSpan? timeout = null;
var explicitPaths = new List<string>();
var projectRoots = new List<string>();
var readingPaths = false;
var readingProjects = false;
var execute = false;
var includeSensitive = false;
var proceedLocked = false;
var elevate = false;
var checkRuleUpdates = false;
string? reportPath = null;
ReportFormat? reportFormat = null;

for (var index = 0; index < args.Length; index++)
{
    switch (args[index])
    {
        case "--timeout" or "-t":
            if (index + 1 >= args.Length || !int.TryParse(args[index + 1], out var seconds) || seconds <= 0)
            {
                Console.Error.WriteLine("--timeout için pozitif bir saniye değeri gerekir.");
                return 2;
            }

            timeout = TimeSpan.FromSeconds(seconds);
            index++;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--rules" or "-r":
            if (index + 1 >= args.Length)
            {
                Console.Error.WriteLine("--rules için bir dosya yolu gerekir.");
                return 2;
            }

            rulesPath = args[index + 1];
            index++;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--paths" or "-p":
            readingPaths = true;
            readingProjects = false;
            break;

        case "--projects":
            readingProjects = true;
            readingPaths = false;
            break;

        case "--execute":
            execute = true;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--yes-sensitive":
            includeSensitive = true;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--proceed-locked":
            proceedLocked = true;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--check-rule-updates":
            checkRuleUpdates = true;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--elevate":
            elevate = true;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--report":
            if (index + 1 >= args.Length)
            {
                Console.Error.WriteLine("--report için bir dosya yolu gerekir.");
                return 2;
            }

            reportPath = Path.GetFullPath(args[index + 1]);
            index++;
            readingPaths = false;
            readingProjects = false;
            break;

        case "--report-format":
            if (index + 1 >= args.Length || !TryParseFormat(args[index + 1], out var parsedFormat))
            {
                Console.Error.WriteLine("--report-format için txt, md veya json gerekir.");
                return 2;
            }

            reportFormat = parsedFormat;
            index++;
            readingPaths = false;
            readingProjects = false;
            break;

        default:
            if (readingProjects)
            {
                projectRoots.Add(Path.GetFullPath(args[index]));
                break;
            }

            if (!readingPaths)
            {
                Console.Error.WriteLine($"Tanınmayan argüman: {args[index]}");
                return 2;
            }

            explicitPaths.Add(Path.GetFullPath(args[index]));
            break;
    }
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
    Console.WriteLine();
    Console.WriteLine("İptal isteniyor...");
};

// Ayarlar kolaylık tercihleridir ve hiçbir güvenlik kapısını gevşetmez; bozuk
// dosya varsayılanlara düşer ve sebebi yazılır.
var settingsStore = SettingsStore.CreateDefault();
var settings = await settingsStore.LoadAsync(cancellation.Token);

if (settingsStore.LastError is { } settingsError)
{
    Console.Error.WriteLine($"ayar uyarısı · {settingsError}");
}

// Komut satırı ayardan üstündür: kullanıcı o an ne yazdıysa o geçerli.
timeout ??= settings.TargetTimeout;
reportFormat ??= FormatFromExtension(reportPath) ?? settings.ReportFormat;

Console.WriteLine(execute
    ? "DevDiskCleaner — SİLME MODU. Silinen dosyalar geri getirilemez."
    : "DevDiskCleaner dry-run — hiçbir şey silinmeyecek.");
Console.WriteLine();

if (execute && explicitPaths.Count > 0)
{
    // --paths hedefleri Sensitive + enabledByDefault:false olarak üretilir: serbest
    // yol ölçülebilir ama silinebilir hedef sayılmaz (plan §3).
    Console.Error.WriteLine("--execute, --paths ile birlikte kullanılamaz: serbest yol silinemez.");
    return 2;
}

if (checkRuleUpdates)
{
    // Elle istenen kontrolde ayardaki "açılışta kontrol et" anahtarı aranmaz:
    // kullanıcı bu argümanı yazarak zaten isteğini belirtti. Adres yoksa veya
    // https değilse istek yapılmaz.
    var updateResult = await RuleUpdateService
        .CreateDefault()
        .CheckAsync(settings with { CheckRuleUpdatesOnStartup = true }, cancellation.Token);

    if (updateResult.IsWarning)
    {
        Console.Error.WriteLine($"kural güncelleme uyarısı · {updateResult.Message}");
    }
    else
    {
        Console.WriteLine($"kural güncelleme · {updateResult.Message}");
    }

    Console.WriteLine();
}
else if (settings.CheckRuleUpdatesOnStartup)
{
    var updateResult = await RuleUpdateService
        .CreateDefault()
        .CheckAsync(settings, cancellation.Token);

    if (updateResult.IsWarning)
    {
        // "Güncelleyemedim" sessizce geçmez; kullanıcı eski kurallarla çalıştığını bilmeli.
        Console.Error.WriteLine($"kural güncelleme uyarısı · {updateResult.Message}");
        Console.WriteLine();
    }
    else if (updateResult.CacheChanged)
    {
        Console.WriteLine($"kural güncelleme · {updateResult.Message}");
        Console.WriteLine();
    }
}

var ruleSet = explicitPaths.Count > 0
    ? AdHocRules.FromPaths(explicitPaths)
    : await RuleLoader.CreateDefault(rulesPath).LoadAsync(cancellation.Token);

foreach (var issue in ruleSet.Issues)
{
    Console.Error.WriteLine(issue.TargetId is null
        ? $"kural uyarısı · {issue.Source}: {issue.Reason}"
        : $"kural uyarısı · {issue.Source} · {issue.TargetId}: {issue.Reason}");
}

if (ruleSet.Issues.Count > 0)
{
    Console.WriteLine();
}

if (ruleSet.Targets.Count == 0)
{
    Console.Error.WriteLine("Taranacak hedef yok.");
    return 2;
}

var guard = new PathGuard(PlanBuilder.CreateScope(ruleSet.Targets));
var builder = new PlanBuilder(
    new DirectoryScanner(new Win32DiskUsageReader()),
    maxParallelTargets: settings.ScanParallelism,
    // Detector'lar olmadan Moderate/Sensitive hedefler kararsız kalır ve silinmez
    // (plan §5). Proje kökü verilmezse kullanıcı profili taranır.
    DetectorRegistry.CreateDefault(
        projectRoots: projectRoots.Count > 0 ? projectRoots : null));

// Yönlendirilmiş çıktıda satır üzerine yazmak günlüğü okunamaz hale getirir.
var interactive = !Console.IsOutputRedirected;
var progressLine = interactive ? new ConsoleProgressLine() : null;
var stopwatch = Stopwatch.StartNew();

var plan = await builder.BuildAsync(
    ruleSet,
    progressLine,
    timeout,
    cancellation.Token);

stopwatch.Stop();
progressLine?.Clear();

foreach (var category in plan.Categories)
{
    Console.WriteLine($"{category.Name} — {ByteFormatter.Format(category.AllocatedBytes)}");

    foreach (var scanned in category.Targets)
    {
        Console.WriteLine($"  {scanned.Target.DisplayName}");
        Console.WriteLine($"    boyut     : {Describe(scanned)}");
        Console.WriteLine($"    risk      : {scanned.Target.Risk}");
        Console.WriteLine($"    yol       : {string.Join(", ", scanned.Target.Method.AffectedPaths)}");
        Console.WriteLine($"    güvenli mi: {scanned.Target.SafetyRationale}");
        Console.WriteLine($"    sonuç     : {scanned.Target.Consequence}");

        if (scanned.HasSparseDiscrepancy)
        {
            Console.WriteLine(
                $"    not       : mantıksal {ByteFormatter.Format(scanned.LogicalBytes)} "
                + "(sparse/sıkıştırılmış — kazanç fiziksel boyut kadardır)");
        }

        if (scanned.DeniedPathCount > 0)
        {
            Console.WriteLine($"    not       : {scanned.DeniedPathCount} yola erişilemedi");
        }

        // Detector açıklaması (plan §5): Docker kapalıysa "ölçülemedi" sebebi,
        // korunan NDK sürümü, kullanılmayan imaj sayısı buradan görünür.
        if (scanned.DetectionNote is { Length: > 0 } detectionNote)
        {
            Console.WriteLine($"    tespit    : {detectionNote}");
        }

        if (!scanned.IsActionable)
        {
            Console.WriteLine("    tespit    : DOĞRULANAMADI — bu hedef silinmez");
        }

        // ★ Tek tek onay isteyen öğeler (plan §5): toplu silme olarak sunulmaz.
        foreach (var item in scanned.Items)
        {
            var size = item.AllocatedBytes is { } bytes
                ? ByteFormatter.Format(bytes)
                : "ölçülemedi";

            Console.WriteLine($"    öğe       : {item.DisplayName} · {size}");
        }

        if (scanned.NeedsItemizedConsent)
        {
            Console.WriteLine(
                "    onay      : her öğe ayrı onaylanır; CLI toplu onay vermez, "
                + "bu hedef için arayüzü kullanın");
        }

        var paths = scanned.Target.Method.AffectedPaths;
        var rejected = paths
            .Where(path => !guard.IsDeletable(path, out _))
            .ToArray();

        Console.WriteLine(rejected.Length == 0
            ? "    guard     : kapsamda"
            : $"    guard     : REDDEDİLDİ — {Reasons(guard, rejected)}");

        Console.WriteLine();
    }
}

Console.WriteLine(
    $"Toplam: {ByteFormatter.Format(plan.TotalAllocatedBytes)} diskte · "
    + $"{plan.TotalFileCount} dosya · {stopwatch.Elapsed.TotalSeconds:0.0} sn");

var unreliable = plan.UnreliableTargets.ToArray();

if (plan.Cancelled)
{
    Console.WriteLine("Tarama iptal edildi — sonuç kısmi.");
}

if (unreliable.Length > 0)
{
    Console.WriteLine(
        $"Uyarı: {unreliable.Length} hedef tam ölçülemedi. Bu bir \"0 bayt\" sonucu değildir.");
}

if (!execute)
{
    if (reportPath is not null)
    {
        // Dry-run raporu: ne silinecek, neden güvenli, sonucu ne (plan §7 adım 4).
        var dryRunSelection = new CleanupSelection(plan.PresentTargets);

        await ReportWriter.WriteToFileAsync(
            reportPath,
            ReportWriter.WriteDryRun(dryRunSelection, reportFormat.Value),
            cancellation.Token);

        Console.WriteLine($"Rapor yazıldı: {reportPath}");
    }

    return unreliable.Length > 0 || plan.Cancelled ? 1 : 0;
}

// --- Silme ---

var candidates = plan.PresentTargets
    .Where(scanned => includeSensitive
        ? scanned.Status == ScanStatus.Ok && scanned.AllocatedBytes > 0
        : scanned.IsSelectedByDefault)
    .ToArray();

if (candidates.Length == 0)
{
    Console.WriteLine("Silinecek hedef yok.");
    return unreliable.Length > 0 ? 1 : 0;
}

var selection = new CleanupSelection(
    candidates,
    // Hassas hedef ancak --yes-sensitive ile seçilebildiği için yazılı onay o
    // bayrakla verilmiş sayılır; UI'daki "SİL" kutusunun CLI karşılığı bu.
    includeSensitive ? CleanupSelection.RequiredConfirmationWord : null,
    proceedLocked ? LockPolicy.ProceedAnyway : LockPolicy.Skip);

// ★ Tek tek onay isteyen hedefler seçimden düşer: CLI öğe öğe onay toplamıyor ve
// "hepsini onayla" kısayolu bilinçli olarak yok (plan §5 Docker volume kuralı).
// Sessizce düşmemeleri gerekir, yoksa kullanıcı sildiğini sanır.
var itemized = candidates.Where(scanned => scanned.NeedsItemizedConsent).ToArray();

foreach (var scanned in itemized)
{
    Console.WriteLine(
        $"Atlandı: {scanned.Target.DisplayName} — {scanned.Items.Count} öğenin her biri "
        + "ayrı onay gerektiriyor, bunun için arayüzü kullanın.");
}

if (!selection.IsApproved)
{
    Console.Error.WriteLine(selection.RejectionReason);
    return 2;
}

Console.WriteLine();
Console.WriteLine($"{selection.Targets.Count} hedef silinecek · "
    + $"tahmini kazanç {ByteFormatter.Format(selection.EstimatedAllocatedBytes)}");

var journal = ExecutionJournal.CreateDefault();

// ★ Yönetici hedefleri yalnızca --elevate ile devredilir. Bayrak yoksa broker
// verilmez ve o hedefler atlanır: uygulama kendini sessizce yükseltmez (plan §9).
IElevationBroker? elevationBroker = null;

if (elevate)
{
    var launcher = new ElevatedProcessLauncher();

    if (launcher.IsAvailable)
    {
        elevationBroker = new NamedPipeElevationBroker(launcher, rulesPath);
    }
    else
    {
        Console.Error.WriteLine(
            $"Uyarı: yükseltilmiş yardımcı süreç bulunamadı ({launcher.ExecutablePath}). "
            + "Yönetici gerektiren hedefler atlanacak.");
    }
}

var runner = new CleanupRunner(
    new FileSystemExecutor(guard, new Win32DiskUsageReader()),
    new CommandExecutor(),
    new PreflightChecks(guard, new RestartManagerLockDetector()),
    journal,
    new DriveFreeSpaceReader(),
    elevationBroker);

var executionReport = await runner.ExecuteAsync(selection, progress: null, cancellation.Token);

Console.WriteLine();

foreach (var result in executionReport.Results)
{
    Console.WriteLine($"  {result.Target.DisplayName}: {DescribeOutcome(result)}");
}

Console.WriteLine();
Console.WriteLine(
    $"Boşaltıldı: {ByteFormatter.Format(executionReport.TotalFreedBytes)} · "
    + $"{executionReport.TotalDeletedFileCount} dosya · "
    + $"{executionReport.Elapsed.TotalSeconds:0.0} sn");

Console.WriteLine(executionReport.MeasuredFreeSpaceDelta is { } measured
    ? $"Diskte ölçülen değişim: {ByteFormatter.Format(Math.Max(measured, 0))}"
    : "Diskte ölçülen değişim okunamadı — bu bir \"0 bayt\" sonucu değildir.");

Console.WriteLine($"Günlük: {journal.Path}");

if (journal.LastError is { } journalError)
{
    Console.Error.WriteLine($"Uyarı: günlük yazılamadı — {journalError}");
}

if (reportPath is not null)
{
    await ReportWriter.WriteToFileAsync(
        reportPath,
        ReportWriter.WriteResult(executionReport, reportFormat.Value),
        CancellationToken.None);

    Console.WriteLine($"Rapor yazıldı: {reportPath}");
}

var problems = executionReport.Problems.ToArray();

if (problems.Length > 0)
{
    Console.Error.WriteLine($"Uyarı: {problems.Length} hedefte sorun var (kısmi, hata veya guard reddi).");
}

return problems.Length > 0 || executionReport.Cancelled ? 1 : 0;

static bool TryParseFormat(string value, out ReportFormat format)
{
    switch (value.ToLowerInvariant())
    {
        case "txt" or "text" or "plain":
            format = ReportFormat.PlainText;
            return true;
        case "md" or "markdown":
            format = ReportFormat.Markdown;
            return true;
        case "json":
            format = ReportFormat.Json;
            return true;
        default:
            format = ReportFormat.PlainText;
            return false;
    }
}

// Uzantı biçimi belirler: kullanıcı .json yazdıysa düz metin yazmak şaşırtıcı olur.
static ReportFormat? FormatFromExtension(string? path) => path is null
    ? null
    : Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" => ReportFormat.Json,
        ".md" => ReportFormat.Markdown,
        ".txt" => ReportFormat.PlainText,
        _ => null
    };

static string Describe(ScannedTarget scanned) => scanned.Status switch
{
    ScanStatus.Ok => $"{ByteFormatter.Format(scanned.AllocatedBytes)} ({scanned.FileCount} dosya)",
    ScanStatus.PartiallyDenied => $"≥ {ByteFormatter.Format(scanned.AllocatedBytes)} (kısmi ölçüm)",
    ScanStatus.NotFound => "yok (bu makinede kurulu değil)",
    ScanStatus.Locked => "ölçülemedi — kilitli",
    ScanStatus.DetectionFailed => "ölçülemedi — tespit doğrulanamadı",
    ScanStatus.TimedOut => "ölçülemedi — zaman aşımı",
    ScanStatus.Cancelled => "ölçülemedi — iptal",
    _ => scanned.Status.ToString()
};

static string Reasons(PathGuard guard, IEnumerable<string> paths)
{
    var reasons = new List<string>();

    foreach (var path in paths)
    {
        guard.IsDeletable(path, out var reason);
        reasons.Add($"{path}: {reason}");
    }

    return string.Join("; ", reasons);
}

static string DescribeOutcome(TargetExecutionResult result)
{
    var head = result.Outcome switch
    {
        CleanupOutcome.Succeeded =>
            $"{ByteFormatter.Format(result.FreedBytes)} boşaltıldı ({result.DeletedFileCount} dosya)",
        CleanupOutcome.PartiallySucceeded =>
            $"kısmen temizlendi — {ByteFormatter.Format(result.FreedBytes)}, "
            + $"{result.FailedFileCount} yol silinemedi",
        CleanupOutcome.Skipped => "atlandı",
        CleanupOutcome.NotFound => "yok (silinecek bir şey kalmamış)",
        CleanupOutcome.BlockedByGuard => "GUARD REDDETTİ — silinmedi",
        CleanupOutcome.Failed => "silinemedi",
        CleanupOutcome.Cancelled => "iptal edildi — dokunulmadı",
        _ => result.Outcome.ToString()
    };

    var fallback = result.UsedFallback
        ? " · araç komutu çalışmadı, klasör elle boşaltıldı"
        : string.Empty;

    return result.Detail is null ? head + fallback : $"{head}{fallback} · {result.Detail}";
}

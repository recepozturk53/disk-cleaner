using System.Diagnostics;
using DevDiskCleaner.Cli;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;

// Faz 2 çıktısı: kural tabanlı dry-run. HİÇBİR ŞEY SİLMEZ — kuralları yükler,
// hedefleri ölçer ve PathGuard'ın kararını gösterir. Silme Faz 3'te gelir.

if (args.Any(argument => argument is "-h" or "--help" or "/?"))
{
    Console.WriteLine("""
        DevDiskCleaner — dry-run tarayıcı (Faz 2)

        Kullanım:
          ddc [--rules <dosya>] [--timeout <saniye>]
          ddc --paths <klasör> [<klasör> ...] [--timeout <saniye>]

        Varsayılan olarak gömülü kurallar + %APPDATA%\DevDiskCleaner\rules.json
        yüklenir, hedefler taranır ve kategori bazında raporlanır.
        --paths verilirse kural yerine o klasörler taranır (Faz 1 davranışı).

        Bu sürüm hiçbir şey SİLMEZ. İptal için Ctrl+C.
        """);
    return 0;
}

string? rulesPath = null;
TimeSpan? timeout = null;
var explicitPaths = new List<string>();
var readingPaths = false;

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
            break;

        case "--paths" or "-p":
            readingPaths = true;
            break;

        default:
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

Console.WriteLine("DevDiskCleaner dry-run — hiçbir şey silinmeyecek.");
Console.WriteLine();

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
var builder = new PlanBuilder(new DirectoryScanner(new Win32DiskUsageReader()));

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

        var paths = scanned.Target.Method.AffectedPaths;
        var rejected = paths
            .Where(path => !guard.IsDeletable(path, out _))
            .ToArray();

        Console.WriteLine(rejected.Length == 0
            ? "    guard     : kapsamda — Faz 3'te silinebilir"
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

return unreliable.Length > 0 || plan.Cancelled ? 1 : 0;

static string Describe(ScannedTarget scanned) => scanned.Status switch
{
    ScanStatus.Ok => $"{ByteFormatter.Format(scanned.AllocatedBytes)} ({scanned.FileCount} dosya)",
    ScanStatus.PartiallyDenied => $"≥ {ByteFormatter.Format(scanned.AllocatedBytes)} (kısmi ölçüm)",
    ScanStatus.NotFound => "yok (bu makinede kurulu değil)",
    ScanStatus.Locked => "ölçülemedi — kilitli",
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

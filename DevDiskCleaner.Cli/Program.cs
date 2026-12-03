using System.Diagnostics;
using DevDiskCleaner.Cli;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;

// Faz 1 çıktısı: konsol dry-run. HİÇBİR ŞEY SİLMEZ — sadece ölçer ve
// PathGuard'ın kararını gösterir. Silme Faz 3'te gelir.

if (args.Length == 0 || args[0] is "-h" or "--help" or "/?")
{
    Console.WriteLine("""
        DevDiskCleaner — dry-run tarayıcı (Faz 1)

        Kullanım:
          ddc <klasör> [<klasör> ...] [--timeout <saniye>]

        Verilen klasörleri tarar, diskte gerçekten kaplanan yeri (allocated) ölçer
        ve her yol için PathGuard'ın silme kararını yazar.

        Bu sürüm hiçbir şey SİLMEZ. İptal için Ctrl+C.
        """);
    return 0;
}

var paths = new List<string>();
TimeSpan? timeout = null;

for (var index = 0; index < args.Length; index++)
{
    if (args[index] is "--timeout" or "-t")
    {
        if (index + 1 >= args.Length || !int.TryParse(args[index + 1], out var seconds) || seconds <= 0)
        {
            Console.Error.WriteLine("--timeout için pozitif bir saniye değeri gerekir.");
            return 2;
        }

        timeout = TimeSpan.FromSeconds(seconds);
        index++;
        continue;
    }

    paths.Add(Path.GetFullPath(args[index]));
}

if (paths.Count == 0)
{
    Console.Error.WriteLine("Taranacak klasör verilmedi.");
    return 2;
}

// Kural kapsamı Faz 2'de kural dosyasından gelecek. Faz 1'de kapsam,
// kullanıcının komut satırında verdiği köklerden oluşur.
var guard = new PathGuard(new RuleScope(paths));
var scanner = new DirectoryScanner(new Win32DiskUsageReader());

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

long totalAllocated = 0;
long totalLogical = 0;
var totalFiles = 0;
var hadUnreliableResult = false;

// Yönlendirilmiş çıktıda (dosya, boru hattı) satır üzerine yazmak anlamsızdır ve
// günlüğü okunamaz hale getirir; o durumda ilerleme hiç basılmaz.
var interactive = !Console.IsOutputRedirected;

foreach (var path in paths)
{
    var stopwatch = Stopwatch.StartNew();
    var progress = interactive ? new ConsoleProgressLine() : null;

    var summary = await scanner.ScanAsync(path, progress, timeout, cancellation.Token);
    stopwatch.Stop();

    progress?.Clear();

    Console.WriteLine($"{path}");
    Console.WriteLine($"  durum        : {Describe(summary.Status)}");
    Console.WriteLine($"  diskte       : {ByteFormatter.Format(summary.AllocatedBytes)}");

    if (summary.HasSparseDiscrepancy)
    {
        Console.WriteLine(
            $"  mantıksal    : {ByteFormatter.Format(summary.LogicalBytes)} "
            + "(sparse/sıkıştırılmış dosya — kazanç fiziksel boyut kadardır)");
    }

    Console.WriteLine($"  dosya        : {summary.FileCount}");
    Console.WriteLine($"  süre         : {stopwatch.Elapsed.TotalSeconds:0.0} sn");

    if (summary.DeniedPathCount > 0)
    {
        Console.WriteLine($"  erişilemeyen : {summary.DeniedPathCount} yol (boyut gerçekte daha büyük)");
    }

    if (summary.SkippedReparsePointCount > 0)
    {
        Console.WriteLine($"  atlanan link : {summary.SkippedReparsePointCount} junction/symlink (izlenmedi)");
    }

    Console.WriteLine(guard.IsDeletable(path, out var reason)
        ? "  silme kararı : kapsamda — Faz 3'te silinebilir"
        : $"  silme kararı : REDDEDİLDİ — {reason}");

    Console.WriteLine();

    totalAllocated += summary.AllocatedBytes;
    totalLogical += summary.LogicalBytes;
    totalFiles += summary.FileCount;

    if (summary.Status is not (ScanStatus.Ok or ScanStatus.NotFound))
    {
        hadUnreliableResult = true;
    }

    if (cancellation.IsCancellationRequested)
    {
        break;
    }
}

Console.WriteLine($"Toplam: {ByteFormatter.Format(totalAllocated)} diskte, {totalFiles} dosya");

if (totalLogical > totalAllocated)
{
    Console.WriteLine($"        (mantıksal toplam {ByteFormatter.Format(totalLogical)} — fark sparse dosyalardan)");
}

if (hadUnreliableResult)
{
    Console.WriteLine("Uyarı: bazı hedefler tam ölçülemedi. Bu bir \"0 bayt\" sonucu değildir.");
    return 1;
}

return 0;

static string Describe(ScanStatus status) => status switch
{
    ScanStatus.Ok => "tam ölçüldü",
    ScanStatus.PartiallyDenied => "kısmi — bazı yollara erişilemedi",
    ScanStatus.NotFound => "yol bulunamadı",
    ScanStatus.Locked => "kilitli — ölçülemedi",
    ScanStatus.TimedOut => "zaman aşımı — ölçüm kısmi",
    ScanStatus.Cancelled => "iptal edildi — ölçüm kısmi",
    _ => status.ToString()
};

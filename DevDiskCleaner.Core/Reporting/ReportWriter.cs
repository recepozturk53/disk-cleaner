using System.Globalization;
using System.Text;
using System.Text.Json;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Core.Reporting;

/// <summary>
/// Dry-run ve sonuç raporlarını metne çevirir (plan §7 adım 4 ve 6, Faz 5).
/// </summary>
/// <remarks>
/// <para>
/// ★ Rapor üretimi Core'da, UI'da değil: aynı metin WPF'ten de CLI'dan da çıkmalı.
/// Kullanıcı "ne silinecek" sorusunu yanıtlamak için raporu bir yere yapıştıracak;
/// iki arayüzün farklı rapor üretmesi güveni bozar.
/// </para>
/// <para>
/// ★ Her satır <b>yol, boyut, risk, neden güvenli ve sonuç</b> taşır (plan §7).
/// Yalnızca boyut listelemek yetmez: kullanıcı neyi neden sildiğini bilmeli
/// (kabul kriteri 8).
/// </para>
/// <para>
/// ★ Ölçülemeyen hedefte boyut yerine "ölçülemedi" yazılır; <c>"0 B"</c> ile
/// karıştırılmaz (plan §4, kabul kriteri 5).
/// </para>
/// </remarks>
public static class ReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// Onaya sunulacak dry-run raporunu üretir: ne silinecek, ne kadar, neden güvenli,
    /// sonucu ne.
    /// </summary>
    /// <param name="selection">Kullanıcının işaretlediği seçim.</param>
    /// <param name="format">Çıktı biçimi.</param>
    /// <param name="generatedAt">Rapor zamanı; verilmezse şimdi.</param>
    public static string WriteDryRun(
        CleanupSelection selection,
        ReportFormat format = ReportFormat.PlainText,
        DateTimeOffset? generatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(selection);

        var stamp = generatedAt ?? DateTimeOffset.Now;

        return format switch
        {
            ReportFormat.Json => WriteDryRunJson(selection, stamp),
            ReportFormat.Markdown => WriteDryRunMarkdown(selection, stamp),
            _ => WriteDryRunText(selection, stamp)
        };
    }

    /// <summary>
    /// Yürütme sonrası sonuç raporunu üretir: hangi hedefte ne oldu, ne kadar
    /// kazanıldı, ne atlandı.
    /// </summary>
    /// <param name="report">Yürütme raporu.</param>
    /// <param name="format">Çıktı biçimi.</param>
    /// <param name="generatedAt">Rapor zamanı; verilmezse şimdi.</param>
    public static string WriteResult(
        ExecutionReport report,
        ReportFormat format = ReportFormat.PlainText,
        DateTimeOffset? generatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(report);

        var stamp = generatedAt ?? DateTimeOffset.Now;

        return format switch
        {
            ReportFormat.Json => WriteResultJson(report, stamp),
            ReportFormat.Markdown => WriteResultMarkdown(report, stamp),
            _ => WriteResultText(report, stamp)
        };
    }

    /// <summary>
    /// Raporu dosyaya yazar ve yazılan yolu döndürür.
    /// </summary>
    /// <param name="path">Hedef dosya; klasörü yoksa oluşturulur.</param>
    /// <param name="content">Yazılacak metin.</param>
    /// <param name="ct">İptal belirteci.</param>
    /// <remarks>
    /// ★ Rapor yazma <see cref="Safety.PathGuard" />'dan geçmez ve geçmemeli: burada
    /// hiçbir şey <b>silinmiyor</b>, dosya oluşturuluyor. Guard silme kapısıdır;
    /// her dosya işlemine uygulamak onu anlamsızlaştırır.
    /// </remarks>
    public static async Task WriteToFileAsync(string path, string content, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));

        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Zaman damgalı varsayılan rapor dosya adı
    /// (<c>devdiskcleaner-rapor-20261204-143000.txt</c>).
    /// </summary>
    /// <param name="format">Uzantıyı belirleyen biçim.</param>
    /// <param name="generatedAt">Zaman; verilmezse şimdi.</param>
    public static string SuggestFileName(ReportFormat format, DateTimeOffset? generatedAt = null)
    {
        var stamp = (generatedAt ?? DateTimeOffset.Now).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        var extension = format switch
        {
            ReportFormat.Json => "json",
            ReportFormat.Markdown => "md",
            _ => "txt"
        };

        return $"devdiskcleaner-rapor-{stamp}.{extension}";
    }

    private static string WriteDryRunText(CleanupSelection selection, DateTimeOffset stamp)
    {
        var text = new StringBuilder();

        text.AppendLine("DevDiskCleaner — dry-run raporu (hiçbir şey silinmedi)");
        text.AppendLine(Stamp(stamp));
        text.AppendLine();
        text.AppendLine(string.Create(
            CultureInfo.GetCultureInfo("tr-TR"),
            $"{selection.Targets.Count} hedef · {ByteText.Format(selection.EstimatedAllocatedBytes)} · {selection.FileCount:N0} dosya"));
        text.AppendLine();

        foreach (var scanned in selection.Targets)
        {
            var target = scanned.Target;

            text.AppendLine($"[{RiskText(target.Risk)}] {target.DisplayName} — {SizeText(scanned)}");

            foreach (var path in target.Method.AffectedPaths)
            {
                text.AppendLine($"  yol: {path}");
            }

            if (target.Method is CleanupMethod.ToolCommand command)
            {
                text.AppendLine($"  komut: {command.Exe} {command.Arguments}");
            }

            text.AppendLine($"  neden güvenli: {target.SafetyRationale}");
            text.AppendLine($"  sonuç: {target.Consequence}");

            if (target.RequiresElevation)
            {
                text.AppendLine("  ⚠ yönetici yetkisi gerekir (ayrı yükseltilmiş süreçte çalışır)");
            }

            if (scanned.DetectionNote is { } note)
            {
                text.AppendLine($"  tespit: {note}");
            }

            if (scanned.HasSparseDiscrepancy)
            {
                text.AppendLine(
                    $"  not: mantıksal boyut {ByteText.Format(scanned.LogicalBytes)}, "
                    + $"diskte kapladığı {ByteText.Format(scanned.AllocatedBytes)} (sparse dosya)");
            }

            text.AppendLine();
        }

        AppendUnreliableWarning(text, selection);

        return text.ToString();
    }

    private static string WriteDryRunMarkdown(CleanupSelection selection, DateTimeOffset stamp)
    {
        var text = new StringBuilder();

        text.AppendLine("# DevDiskCleaner — dry-run raporu");
        text.AppendLine();
        text.AppendLine($"_{Stamp(stamp)} · hiçbir şey silinmedi_");
        text.AppendLine();
        text.AppendLine(
            $"**{selection.Targets.Count} hedef · {ByteText.Format(selection.EstimatedAllocatedBytes)}**");
        text.AppendLine();
        text.AppendLine("| Hedef | Boyut | Risk | Yol | Neden güvenli | Sonuç |");
        text.AppendLine("|---|---|---|---|---|---|");

        foreach (var scanned in selection.Targets)
        {
            var target = scanned.Target;

            text.AppendLine(string.Join(" | ",
                "| " + Cell(target.DisplayName),
                Cell(SizeText(scanned)),
                Cell(RiskText(target.Risk) + (target.RequiresElevation ? " · yönetici" : string.Empty)),
                Cell(string.Join("<br>", target.Method.AffectedPaths)),
                Cell(target.SafetyRationale),
                Cell(target.Consequence) + " |"));
        }

        text.AppendLine();
        AppendUnreliableWarning(text, selection);

        return text.ToString();
    }

    private static string WriteDryRunJson(CleanupSelection selection, DateTimeOffset stamp)
        => JsonSerializer.Serialize(
            new
            {
                kind = "dry-run",
                generatedAt = stamp,
                targetCount = selection.Targets.Count,
                estimatedAllocatedBytes = selection.EstimatedAllocatedBytes,
                fileCount = selection.FileCount,
                requiresTypedConfirmation = selection.RequiresTypedConfirmation,
                targets = selection.Targets.Select(scanned => new
                {
                    id = scanned.Target.Id,
                    displayName = scanned.Target.DisplayName,
                    category = scanned.Target.Category,
                    risk = scanned.Target.Risk.ToString(),
                    requiresElevation = scanned.Target.RequiresElevation,
                    paths = scanned.Target.Method.AffectedPaths,
                    // ★ Kazanç her zaman AllocatedBytes; mantıksal boyut ayrı alan
                    // (plan §2 sparse dosya yalanı).
                    allocatedBytes = scanned.AllocatedBytes,
                    logicalBytes = scanned.LogicalBytes,
                    fileCount = scanned.FileCount,
                    status = scanned.Status.ToString(),
                    // "Ölçemedim" makine okuyucusuna da ayrı alan olarak bildirilir.
                    measurementReliable = scanned.IsMeasurementReliable,
                    safetyRationale = scanned.Target.SafetyRationale,
                    consequence = scanned.Target.Consequence,
                    detectionNote = scanned.DetectionNote
                })
            },
            JsonOptions);

    private static string WriteResultText(ExecutionReport report, DateTimeOffset stamp)
    {
        var text = new StringBuilder();

        text.AppendLine("DevDiskCleaner — sonuç raporu");
        text.AppendLine(Stamp(stamp));
        text.AppendLine();
        text.AppendLine(
            $"{ByteText.Format(report.TotalFreedBytes)} boşaltıldı · "
            + $"{report.TotalDeletedFileCount} dosya silindi · "
            + $"süre {report.Elapsed.TotalSeconds:0.0} sn");

        text.AppendLine(report.MeasuredFreeSpaceDelta is { } delta
            ? $"Diskte ölçülen değişim: {ByteText.Format(delta)}"
            : "Diskte ölçülen değişim okunamadı — bu bir \"0 bayt\" sonucu değildir.");

        if (report.Cancelled)
        {
            text.AppendLine("Yürütme iptal edildi — kalan hedeflere dokunulmadı.");
        }

        text.AppendLine();

        foreach (var result in report.Results)
        {
            text.AppendLine($"{result.Target.DisplayName}: {OutcomeText(result)}");
        }

        return text.ToString();
    }

    private static string WriteResultMarkdown(ExecutionReport report, DateTimeOffset stamp)
    {
        var text = new StringBuilder();

        text.AppendLine("# DevDiskCleaner — sonuç raporu");
        text.AppendLine();
        text.AppendLine($"_{Stamp(stamp)}_");
        text.AppendLine();
        text.AppendLine($"**{ByteText.Format(report.TotalFreedBytes)} boşaltıldı**"
            + $" · {report.TotalDeletedFileCount} dosya");
        text.AppendLine();
        text.AppendLine("| Hedef | Sonuç | Kazanç | Ayrıntı |");
        text.AppendLine("|---|---|---|---|");

        foreach (var result in report.Results)
        {
            text.AppendLine(string.Join(" | ",
                "| " + Cell(result.Target.DisplayName),
                Cell(OutcomeLabel(result.Outcome)),
                Cell(ByteText.Format(result.FreedBytes)),
                Cell(result.Detail ?? string.Empty) + " |"));
        }

        return text.ToString();
    }

    private static string WriteResultJson(ExecutionReport report, DateTimeOffset stamp)
        => JsonSerializer.Serialize(
            new
            {
                kind = "result",
                generatedAt = stamp,
                cancelled = report.Cancelled,
                totalFreedBytes = report.TotalFreedBytes,
                totalDeletedFileCount = report.TotalDeletedFileCount,
                totalFailedFileCount = report.TotalFailedFileCount,
                measuredFreeSpaceDelta = report.MeasuredFreeSpaceDelta,
                elapsedSeconds = report.Elapsed.TotalSeconds,
                results = report.Results.Select(result => new
                {
                    id = result.Target.Id,
                    displayName = result.Target.DisplayName,
                    outcome = result.Outcome.ToString(),
                    freedBytes = result.FreedBytes,
                    deletedFileCount = result.DeletedFileCount,
                    failedFileCount = result.FailedFileCount,
                    usedFallback = result.UsedFallback,
                    detail = result.Detail
                })
            },
            JsonOptions);

    private static void AppendUnreliableWarning(StringBuilder text, CleanupSelection selection)
    {
        var unreliable = selection.Targets.Where(target => !target.IsMeasurementReliable).ToArray();

        if (unreliable.Length == 0)
        {
            return;
        }

        text.AppendLine(
            $"⚠ {unreliable.Length} hedef tam ölçülemedi (kilit, erişim reddi veya zaman aşımı). "
            + "Gerçek kazanç raporlanandan farklı olabilir; bu bir \"0 bayt\" sonucu değildir.");
    }

    private static string SizeText(ScannedTarget scanned) => scanned.IsMeasurementReliable
        ? ByteText.Format(scanned.AllocatedBytes)
        : "ölçülemedi";

    private static string RiskText(RiskLevel risk) => risk switch
    {
        RiskLevel.Safe => "Güvenli",
        RiskLevel.Moderate => "Orta",
        RiskLevel.Sensitive => "HASSAS",
        _ => risk.ToString()
    };

    private static string OutcomeLabel(CleanupOutcome outcome) => outcome switch
    {
        CleanupOutcome.Succeeded => "temizlendi",
        CleanupOutcome.PartiallySucceeded => "kısmen temizlendi",
        CleanupOutcome.Skipped => "atlandı",
        CleanupOutcome.NotFound => "yok",
        CleanupOutcome.BlockedByGuard => "güvenlik kontrolü reddetti",
        CleanupOutcome.Failed => "silinemedi",
        CleanupOutcome.Cancelled => "iptal edildi",
        _ => outcome.ToString()
    };

    private static string OutcomeText(TargetExecutionResult result)
    {
        var head = result.Outcome switch
        {
            CleanupOutcome.Succeeded =>
                $"{ByteText.Format(result.FreedBytes)} boşaltıldı ({result.DeletedFileCount} dosya)",
            CleanupOutcome.PartiallySucceeded =>
                $"kısmen temizlendi — {ByteText.Format(result.FreedBytes)}, "
                + $"{result.FailedFileCount} yol silinemedi",
            _ => OutcomeLabel(result.Outcome)
        };

        var fallback = result.UsedFallback
            ? " · araç komutu çalışmadı, klasör elle boşaltıldı"
            : string.Empty;

        return result.Detail is null ? head + fallback : $"{head}{fallback} · {result.Detail}";
    }

    /// <summary>
    /// Markdown tablo hücresi: boru işareti ve satır sonu tabloyu bozar, kaçırılır.
    /// </summary>
    private static string Cell(string value) => value
        .Replace("|", @"\|", StringComparison.Ordinal)
        .Replace("\r\n", " ", StringComparison.Ordinal)
        .Replace("\n", " ", StringComparison.Ordinal);

    private static string Stamp(DateTimeOffset stamp)
        => stamp.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.GetCultureInfo("tr-TR"));
}

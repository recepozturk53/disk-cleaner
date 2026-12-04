using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// "Bu araç/klasör bu makinede var mı?" sorusunu cevaplayan detector (plan §5).
/// Python/Node araç zincirleri, IDE'ler ve genel önbellekler bunu kullanır.
/// </summary>
/// <remarks>
/// <para>
/// Bu hedeflerde korunacak bir sürüm veya tek tek onaylanacak öğe yoktur: hedef
/// yolu ya var ya yok. Detector'ın işi "yok" ile "ölçülemedi"yi ayırmak ve kilit
/// riskini kullanıcıya önceden bildirmek.
/// </para>
/// <para>
/// ★ Kilit uyarısı plan §5'ten geliyor: oturumda <c>uv cache clean</c> "Cache is
/// currently in-use" ile 300 saniye bekleyip zaman aşımına düştü; sebebi bir MCP
/// sunucusu çalıştıran <c>uvx</c> süreciydi. Hedefin <c>blockingProcesses</c> listesi
/// doluysa kullanıcı bunu <b>silmeyi denemeden önce</b> görür. Süreç
/// <b>öldürülmez</b> — plan §8'in kuralı: uygulama kendi inisiyatifiyle süreç
/// kapatmaz.
/// </para>
/// </remarks>
public sealed class ToolPresenceDetector : IToolDetector
{
    private readonly Func<string, bool> _directoryExists;
    private readonly Func<string, bool> _fileExists;
    private readonly Func<string, IReadOnlyList<int>> _findProcesses;

    /// <param name="name">
    /// Kural dosyasındaki <c>detector</c> değeri (<c>"PythonToolchain"</c>,
    /// <c>"NodeToolchain"</c>, <c>"Ide"</c>, <c>"GenericCache"</c>).
    /// </param>
    /// <param name="directoryExists">Klasör varlık kontrolü; testler için değiştirilebilir.</param>
    /// <param name="fileExists">Dosya varlık kontrolü; testler için değiştirilebilir.</param>
    /// <param name="findProcesses">
    /// Verilen ada sahip çalışan süreçlerin pid'lerini döndürür; testler için
    /// değiştirilebilir.
    /// </param>
    public ToolPresenceDetector(
        string name,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? fileExists = null,
        Func<string, IReadOnlyList<int>>? findProcesses = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name;
        _directoryExists = directoryExists ?? Directory.Exists;
        _fileExists = fileExists ?? File.Exists;
        _findProcesses = findProcesses ?? FindProcessesByName;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public Task<DetectionResult> DetectAsync(CleanupTarget target, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        var paths = target.Method.AffectedPaths;

        // Yolu olmayan araç komutu hedefi (ör. ölçülecek klasörü bilinmeyen):
        // varlığı doğrulanamaz, ama komut hedefin kendi işi — engellenmez.
        if (paths.Count == 0)
        {
            return Task.FromResult(DetectionResult.Detected(null));
        }

        var present = paths.Any(path => _directoryExists(path) || _fileExists(path));

        if (!present)
        {
            return Task.FromResult(DetectionResult.NotInstalled(
                "Bu araç veya önbellek klasörü bu makinede yok."));
        }

        var blocking = FindBlockingProcesses(target, ct);

        return Task.FromResult(DetectionResult.Detected(blocking.Count == 0
            ? null
            // Uyarı, engel değil: kullanıcı yine de seçebilir, kilit tespiti
            // yürütmeden hemen önce (PreflightChecks) tekrar yapılır.
            : $"★ Şu an çalışıyor: {string.Join(", ", blocking)}. Önbellek kilitli olabilir "
            + "ve temizleme komutu bekleyebilir. Uygulama süreç kapatmaz; önce bu "
            + "süreçleri kendiniz kapatmak isteyebilirsiniz."));
    }

    private IReadOnlyList<string> FindBlockingProcesses(CleanupTarget target, CancellationToken ct)
    {
        var running = new List<string>();

        foreach (var processName in target.BlockingProcesses)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(processName))
            {
                continue;
            }

            var pids = _findProcesses(processName);

            if (pids.Count > 0)
            {
                running.Add($"{processName} (pid {string.Join(", ", pids)})");
            }
        }

        return running;
    }

    private static IReadOnlyList<int> FindProcessesByName(string name)
    {
        try
        {
            return
            [
                .. System.Diagnostics.Process.GetProcessesByName(name).Select(process =>
                {
                    using (process)
                    {
                        return process.Id;
                    }
                })
            ];
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or System.ComponentModel.Win32Exception
                                              or NotSupportedException)
        {
            // Süreç listesi okunamadı: uyarı verilemez, ama bu hedefi engellemez —
            // gerçek kilit kontrolü yürütme öncesi PreflightChecks'te yapılır.
            return [];
        }
    }
}

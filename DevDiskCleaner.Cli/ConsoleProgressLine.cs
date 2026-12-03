using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.Cli;

/// <summary>
/// İlerlemeyi tek bir konsol satırında günceller.
/// </summary>
/// <remarks>
/// <see cref="Progress{T}"/> kullanılmıyor: bildirimleri senkronizasyon bağlamına
/// kuyruğa aldığı için ilerleme satırı özet satırlarının arasına düşebiliyordu.
/// Burada rapor doğrudan, çağıran iş parçacığında yazılır ve
/// <see cref="Clear"/> satırı kesin olarak temizler.
/// </remarks>
internal sealed class ConsoleProgressLine : IProgress<ScanProgress>, IProgress<PlanProgress>
{
    private const int LineWidth = 90;
    private readonly object _gate = new();
    private bool _dirty;

    /// <summary>Tek klasör taramasının ilerlemesi.</summary>
    public void Report(ScanProgress value)
        => Write($"taranıyor: {value.FilesScanned} dosya, {ByteFormatter.Format(value.AllocatedBytes)}");

    /// <summary>Plan oluşturma ilerlemesi: kaç hedef bitti, şu ana kadar ne bulundu.</summary>
    public void Report(PlanProgress value)
        => Write(
            $"{value.CompletedTargets}/{value.TotalTargets} hedef · "
            + $"{ByteFormatter.Format(value.AllocatedBytesSoFar)} · {value.CurrentTargetName}");

    /// <summary>İlerleme satırını siler; sonraki çıktı temiz satırdan başlar.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            if (!_dirty)
            {
                return;
            }

            Console.Write('\r' + new string(' ', LineWidth) + '\r');
            _dirty = false;
        }
    }

    private void Write(string text)
    {
        lock (_gate)
        {
            Console.Write('\r' + ("  " + text).PadRight(LineWidth));
            _dirty = true;
        }
    }
}

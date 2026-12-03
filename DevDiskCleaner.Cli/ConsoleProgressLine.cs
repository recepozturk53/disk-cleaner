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
internal sealed class ConsoleProgressLine : IProgress<ScanProgress>
{
    private const int LineWidth = 60;
    private readonly object _gate = new();
    private bool _dirty;

    public void Report(ScanProgress value)
    {
        lock (_gate)
        {
            Console.Write(
                $"\r  taranıyor: {value.FilesScanned} dosya, {ByteFormatter.Format(value.AllocatedBytes)}"
                    .PadRight(LineWidth));
            _dirty = true;
        }
    }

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
}

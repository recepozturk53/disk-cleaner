using DevDiskCleaner.Core.Planning;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Onaylanmış seçimi yürüten bileşen (plan §1). Yürütmeye yalnızca
/// <see cref="CleanupSelection"/> girer: serbest yol silinemez.
/// </summary>
public interface ICleanupExecutor
{
    /// <summary>
    /// Seçimi yürütür ve raporu döndürür. Onaylanmamış seçim yürütülmez.
    /// </summary>
    /// <param name="selection">Kullanıcının onayladığı seçim.</param>
    /// <param name="progress">İlerleme bildirimi; gerekmiyorsa <c>null</c>.</param>
    /// <param name="ct">İptal belirteci. İptalde o ana kadarki rapor döner.</param>
    /// <exception cref="InvalidOperationException">
    /// Seçim onaylanmamış (hedef yok veya yazılı onay eksik).
    /// </exception>
    Task<ExecutionReport> ExecuteAsync(
        CleanupSelection selection,
        IProgress<ExecutionProgress>? progress = null,
        CancellationToken ct = default);
}

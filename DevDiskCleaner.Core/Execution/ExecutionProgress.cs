namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Yürütme ilerlemesi: "npm önbelleği temizleniyor... (3/12)".
/// </summary>
/// <param name="CompletedTargets">Biten hedef sayısı.</param>
/// <param name="TotalTargets">Yürütülecek toplam hedef sayısı.</param>
/// <param name="CurrentTargetName">Şu anda işlenen hedefin adı.</param>
/// <param name="FreedBytesSoFar">Şu ana kadar gerçekten boşaltılan fiziksel boyut.</param>
public readonly record struct ExecutionProgress(
    int CompletedTargets,
    int TotalTargets,
    string CurrentTargetName,
    long FreedBytesSoFar);

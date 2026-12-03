namespace DevDiskCleaner.Core.Planning;

/// <summary>
/// Plan oluşturma ilerlemesi (plan §7 adım 2): "Android SDK taranıyor... (12/31)".
/// </summary>
/// <param name="CompletedTargets">Taraması biten hedef sayısı.</param>
/// <param name="TotalTargets">Toplam hedef sayısı.</param>
/// <param name="CurrentTargetName">En son biten hedefin adı.</param>
/// <param name="AllocatedBytesSoFar">Şu ana kadar bulunan fiziksel boyut.</param>
public readonly record struct PlanProgress(
    int CompletedTargets,
    int TotalTargets,
    string CurrentTargetName,
    long AllocatedBytesSoFar);

namespace DevDiskCleaner.Core.Scanning;

/// <summary>
/// Tarama ilerlemesi. <c>IProgress&lt;ScanProgress&gt;</c> ile raporlanır; UI
/// "şu ana kadar bulunan" değerini bundan okur.
/// </summary>
/// <param name="CurrentPath">O an taranan klasör.</param>
/// <param name="FilesScanned">Şu ana kadar okunan dosya sayısı.</param>
/// <param name="AllocatedBytes">Şu ana kadar bulunan fiziksel boyut.</param>
public readonly record struct ScanProgress(string CurrentPath, int FilesScanned, long AllocatedBytes);

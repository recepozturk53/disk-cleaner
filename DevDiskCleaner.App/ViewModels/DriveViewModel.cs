using System;
using System.Collections.Generic;
using System.IO;
using DevDiskCleaner.App.Services;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// Sürücü seçimi satırı (plan §7 adım 1): "C: 347 GB kullanılan / 0 GB boş".
/// </summary>
public sealed class DriveViewModel
{
    private DriveViewModel(string name, long totalBytes, long freeBytes)
    {
        Name = name;
        TotalBytes = totalBytes;
        FreeBytes = freeBytes;
    }

    /// <summary>Sürücü kökü (<c>C:\</c>).</summary>
    public string Name { get; }

    /// <summary>Sürücünün toplam kapasitesi.</summary>
    public long TotalBytes { get; }

    /// <summary>Boş alan.</summary>
    public long FreeBytes { get; }

    /// <summary>Kullanılan alan.</summary>
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);

    /// <summary>Listede gösterilen metin.</summary>
    public string Display =>
        $"{Name}  —  {ByteFormatter.Format(UsedBytes)} kullanılan / {ByteFormatter.Format(FreeBytes)} boş";

    /// <summary>
    /// Hazır (takılı) sabit sürücüleri listeler. Okunamayan sürücü atlanır: bir
    /// sürücünün boyutu okunamıyorsa UI'da yanlış değer göstermek yerine hiç gösterilmez.
    /// </summary>
    public static IReadOnlyList<DriveViewModel> LoadAll()
    {
        var drives = new List<DriveViewModel>();

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                {
                    continue;
                }

                drives.Add(new DriveViewModel(drive.Name, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return drives;
    }
}

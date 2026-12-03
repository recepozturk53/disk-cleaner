using System.Diagnostics;

namespace DevDiskCleaner.Tests.Infrastructure;

/// <summary>
/// Testler için geçici bir dosya ağacı. Hiçbir test gerçek sistem yolunu kullanmaz;
/// her şey bu ağacın altında kurulur ve <see cref="Dispose"/> ile silinir.
/// </summary>
public sealed class TempDirectoryFixture : IDisposable
{
    public TempDirectoryFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "ddc-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    /// <summary>Ağacın kökü. Testlerde allow-list olarak kullanılır.</summary>
    public string Root { get; }

    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>Alt klasör oluşturur, tam yolunu döndürür.</summary>
    public string CreateDirectory(params string[] parts)
    {
        var path = Combine(parts);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Verilen bayt sayısında dosya yazar, tam yolunu döndürür.</summary>
    public string CreateFile(string relativePath, int sizeBytes)
    {
        var path = Combine(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[sizeBytes]);
        return path;
    }

    /// <summary>
    /// <c>mklink /J</c> ile junction kurar. Yetki yoksa <c>false</c> döner;
    /// çağıran test o durumda kendini atlar (CI'da yetki olmayabilir).
    /// </summary>
    public bool TryCreateJunction(string linkRelativePath, string targetPath)
    {
        var link = Combine(linkRelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        return RunCommand("cmd.exe", $"/c mklink /J \"{link}\" \"{targetPath}\"");
    }

    /// <summary>
    /// <c>fsutil sparse</c> ile sparse dosya üretir: mantıksal boyutu büyük,
    /// fiziksel boyutu neredeyse sıfır. Yetki/destek yoksa <c>false</c> döner.
    /// </summary>
    public bool TryCreateSparseFile(string relativePath, long logicalBytes)
    {
        var path = Combine(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
        {
        }

        if (!RunCommand("fsutil.exe", $"sparse setflag \"{path}\""))
        {
            return false;
        }

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
        {
            stream.SetLength(logicalBytes);
        }

        return RunCommand("fsutil.exe", $"sparse queryflag \"{path}\"");
    }

    private static bool RunCommand(string exe, string args)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, args)
            {
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
            {
                return false;
            }

            process.WaitForExit(15_000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

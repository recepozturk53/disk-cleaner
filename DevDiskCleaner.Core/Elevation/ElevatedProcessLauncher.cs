using System.ComponentModel;
using System.Diagnostics;

namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Yardımcı süreci UAC istemiyle başlatan gerçek uygulama (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// Yükseltme <c>UseShellExecute = true</c> + <c>Verb = "runas"</c> ile yapılır; bu,
/// Windows'un belgelenmiş tek yoludur. Manifest'te <c>requireAdministrator</c>
/// olan yalnızca <b>yardımcı</b> çalıştırılabilirdir — ana uygulama normal kullanıcı
/// olarak kalır.
/// </para>
/// <para>
/// ★ Kullanıcı istemi reddederse <see cref="Win32Exception" /> 1223
/// (<c>ERROR_CANCELLED</c>) gelir. Bu bir <b>hata değil</b>, kullanıcının kararıdır;
/// <see cref="ElevationStatus.DeclinedByUser" /> olarak ayrı raporlanır.
/// </para>
/// </remarks>
public sealed class ElevatedProcessLauncher : IElevatedProcessLauncher
{
    /// <summary>Kullanıcının UAC istemini reddettiğini bildiren Win32 hata kodu.</summary>
    private const int ErrorCancelled = 1223;

    /// <summary>Yardımcı çalıştırılabilirin varsayılan dosya adı.</summary>
    public const string DefaultExecutableName = "DevDiskCleaner.Elevated.exe";

    private readonly string _executablePath;

    /// <param name="executablePath">
    /// Yardımcı çalıştırılabilirin tam yolu. Belirtilmezse uygulamanın kendi
    /// klasöründeki <see cref="DefaultExecutableName" /> kullanılır — yoldan
    /// (<c>PATH</c>) arama yapılmaz, böylece aynı adlı başka bir program
    /// yükseltilmiş olarak çalıştırılamaz.
    /// </param>
    public ElevatedProcessLauncher(string? executablePath = null)
    {
        _executablePath = executablePath ?? Path.Combine(AppContext.BaseDirectory, DefaultExecutableName);
    }

    /// <summary>Yardımcı çalıştırılabilirin yolu.</summary>
    public string ExecutablePath => _executablePath;

    /// <inheritdoc />
    public bool IsAvailable => OperatingSystem.IsWindows() && File.Exists(_executablePath);

    /// <inheritdoc />
    public ElevatedLaunch Launch(string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);

        if (!ElevationPipe.IsValidName(pipeName))
        {
            return ElevatedLaunch.Failure(
                ElevationStatus.Rejected,
                "Kanal adı beklenen biçimde değil; yardımcı süreç başlatılmadı.");
        }

        if (!OperatingSystem.IsWindows())
        {
            return ElevatedLaunch.Failure(
                ElevationStatus.Unavailable,
                "Yükseltme yalnızca Windows'ta desteklenir.");
        }

        if (!File.Exists(_executablePath))
        {
            return ElevatedLaunch.Failure(
                ElevationStatus.Unavailable,
                $"Yardımcı süreç bulunamadı: {_executablePath}");
        }

        var info = new ProcessStartInfo
        {
            FileName = _executablePath,
            UseShellExecute = true,
            Verb = "runas",
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        // ★ Komut satırına yalnızca kanal adı girer. Hedef yolu, hedef listesi ve
        // onay metni kanaldan gider (plan §9).
        info.ArgumentList.Add("--pipe");
        info.ArgumentList.Add(pipeName);

        try
        {
            var process = Process.Start(info);

            if (process is null)
            {
                return ElevatedLaunch.Failure(
                    ElevationStatus.Failed,
                    "Yardımcı süreç başlatılamadı (süreç tutamacı alınamadı).");
            }

            return new ElevatedLaunch(
                ElevationStatus.Completed,
                null,
                async ct =>
                {
                    await process.WaitForExitAsync(ct).ConfigureAwait(false);

                    return process.ExitCode;
                });
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == ErrorCancelled)
        {
            return ElevatedLaunch.Failure(
                ElevationStatus.DeclinedByUser,
                "Yönetici izni verilmedi; yönetici gerektiren hedefler atlandı.");
        }
        catch (Exception exception) when (exception is Win32Exception
                                              or InvalidOperationException
                                              or System.Security.SecurityException)
        {
            return ElevatedLaunch.Failure(
                ElevationStatus.Failed,
                "Yardımcı süreç başlatılamadı: " + exception.Message);
        }
    }
}

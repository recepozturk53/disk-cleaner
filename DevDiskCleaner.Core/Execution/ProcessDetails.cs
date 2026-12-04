using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Bir sürecin komut satırını ve parent'ını okur (plan §8). Okunamazsa <c>null</c>
/// döner: eksik bilgi yürütmeyi durdurmaz, ama "bilinmiyor" olarak gösterilir.
/// </summary>
/// <remarks>
/// Komut satırı ve parent pid, başka bir kullanıcının veya yükseltilmiş bir sürecin
/// belleğinden okunamaz. Bu normal durumdur; uygulama yönetici olarak başlatılmaz
/// (plan §9), bu yüzden bazı süreçlerde bu alanlar boş kalır.
/// </remarks>
public static class ProcessDetails
{
    private const int ProcessBasicInformation = 0;

    /// <summary>
    /// Sürecin komut satırını WMI üzerinden okur. Erişim yoksa veya süreç bittiyse
    /// <c>null</c> döner.
    /// </summary>
    /// <param name="processId">Süreç kimliği.</param>
    public static string? TryGetCommandLine(int processId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        // WMI sorgusu System.Management'a bağımlı olmadan, wmic olmadan: CIM üzerinden
        // okumak ek paket gerektirir. Bunun yerine PEB okumayı denemek yükseltilmiş
        // yetki gerektirir. İkisi de garanti olmadığı için komut satırı "en iyi çaba"
        // olarak okunur ve bulunamazsa açıkça bilinmiyor denir.
        return QueryCommandLineViaCim(processId);
    }

    /// <summary>
    /// Sürecin parent'ını döndürür. Okunamazsa <c>(null, null)</c>.
    /// </summary>
    /// <param name="processId">Süreç kimliği.</param>
    public static (int? ParentProcessId, string? ParentName) TryGetParent(int processId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (null, null);
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            var handle = process.Handle;

            var information = new ProcessBasicInformationData();
            var status = NtQueryInformationProcess(
                handle,
                ProcessBasicInformation,
                ref information,
                Marshal.SizeOf<ProcessBasicInformationData>(),
                out _);

            if (status != 0 || information.InheritedFromUniqueProcessId == IntPtr.Zero)
            {
                return (null, null);
            }

            var parentId = information.InheritedFromUniqueProcessId.ToInt32();

            try
            {
                using var parent = Process.GetProcessById(parentId);
                return (parentId, parent.ProcessName);
            }
            catch (Exception exception) when (IsRecoverable(exception))
            {
                // Parent çoktan bitmiş olabilir; pid yine de kullanıcıya bilgi verir.
                return (parentId, null);
            }
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            return (null, null);
        }
    }

    private static string? QueryCommandLineViaCim(int processId)
    {
        // Ek NuGet paketi (System.Management) almamak için PowerShell'in CIM
        // sağlayıcısı kullanılır. Pahalı olduğu için yalnızca kilitleyen süreçler
        // için, hedef başına birkaç kez çağrılır.
        try
        {
            using var process = Process.Start(new ProcessStartInfo(
                "powershell.exe",
                "-NoProfile -NonInteractive -Command "
                + $"\"(Get-CimInstance Win32_Process -Filter 'ProcessId={processId}').CommandLine\"")
            {
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();

            if (!process.WaitForExit(5_000))
            {
                return null;
            }

            var trimmed = output.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            return null;
        }
    }

    private static bool IsRecoverable(Exception exception) => exception
        is ArgumentException
        or InvalidOperationException
        or System.ComponentModel.Win32Exception
        or NotSupportedException
        or IOException;

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformationData
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int informationClass,
        ref ProcessBasicInformationData information,
        int informationLength,
        out int returnLength);
}

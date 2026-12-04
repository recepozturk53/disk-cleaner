using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Windows Restart Manager ile kilit tespiti (plan §8): bir dosyayı hangi süreçlerin
/// tuttuğunu işletim sisteminin kendi kayıt defterinden okur.
/// </summary>
/// <remarks>
/// ★ Bu sınıf süreç <b>öldürmez</b>. Restart Manager'ın kapatma API'leri
/// (<c>RmShutdown</c>) bilinçli olarak kullanılmıyor: plan §8 uyarınca uygulama
/// kendi inisiyatifiyle kullanıcının çalışan işini sonlandırmaz. Karar kullanıcıya
/// <see cref="LockPolicy"/> ile sorulur.
/// <para>
/// Tespit başarısız olursa boş liste döner. Kilit tespiti bir kolaylıktır; güvenlik
/// kontrolü <see cref="Safety.PathGuard"/>'dır.
/// </para>
/// </remarks>
public sealed class RestartManagerLockDetector : ILockDetector
{
    private const int MoreData = 234;
    private const int MaxSessionKeyLength = 64;

    /// <summary>
    /// Tek çağrıda Restart Manager'a kaydedilecek en çok yol sayısı. Çok uzun liste
    /// API'yi yavaşlatır; kilit tespiti yürütmeyi geciktirmemeli.
    /// </summary>
    public const int MaxRegisteredPaths = 64;

    /// <inheritdoc />
    public IReadOnlyList<LockingProcess> GetLockingProcesses(
        IReadOnlyList<string> paths,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        if (!OperatingSystem.IsWindows() || paths.Count == 0)
        {
            return [];
        }

        var files = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Take(MaxRegisteredPaths)
            .ToArray();

        if (files.Length == 0)
        {
            return [];
        }

        var key = new string('\0', MaxSessionKeyLength);

        if (RmStartSession(out var session, 0, key) != 0)
        {
            return [];
        }

        try
        {
            if (RmRegisterResources(session, (uint)files.Length, files, 0, null, 0, null) != 0)
            {
                return [];
            }

            return Query(session, ct);
        }
        finally
        {
            RmEndSession(session);
        }
    }

    private static IReadOnlyList<LockingProcess> Query(uint session, CancellationToken ct)
    {
        uint needed = 0;
        uint count = 0;
        var reason = 0u;

        var status = RmGetList(session, out needed, ref count, null, ref reason);

        if (status != MoreData || needed == 0)
        {
            // 0 dönerse kilitleyen süreç yok; başka hata kodunda tespit yapılamadı.
            return [];
        }

        var entries = new RmProcessInfo[needed];
        count = needed;

        if (RmGetList(session, out needed, ref count, entries, ref reason) != 0)
        {
            return [];
        }

        var result = new List<LockingProcess>((int)count);

        for (var index = 0; index < count; index++)
        {
            ct.ThrowIfCancellationRequested();

            var entry = entries[index];
            var processId = (int)entry.Process.ProcessId;

            if (processId == Environment.ProcessId)
            {
                // Kendi sürecimizi kilit olarak göstermek kullanıcıyı yanıltır.
                continue;
            }

            var name = ResolveName(processId, entry);
            var (parentId, parentName) = ProcessDetails.TryGetParent(processId);

            result.Add(new LockingProcess(
                processId,
                name,
                ProcessDetails.TryGetCommandLine(processId),
                parentId,
                parentName,
                entry.AppName ?? string.Empty));
        }

        return result;
    }

    private static string ResolveName(int processId, RmProcessInfo entry)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // Süreç tespit ile okuma arasında bitmiş olabilir; Restart Manager'ın
            // verdiği ad yine de kullanıcıya bilgi verir.
            return string.IsNullOrWhiteSpace(entry.AppName) ? $"pid {processId}" : entry.AppName;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RmUniqueProcess
    {
        public uint ProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RmProcessInfo
    {
        public RmUniqueProcess Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string AppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string ServiceShortName;

        public uint ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint sessionHandle, int sessionFlags, string sessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint sessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        uint sessionHandle,
        uint fileCount,
        string[]? files,
        uint applicationCount,
        RmUniqueProcess[]? applications,
        uint serviceCount,
        string[]? services);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        uint sessionHandle,
        out uint procInfoNeeded,
        ref uint procInfo,
        RmProcessInfo[]? processInfo,
        ref uint rebootReasons);
}

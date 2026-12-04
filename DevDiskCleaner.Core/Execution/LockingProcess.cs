namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Bir hedefi kilitleyen süreç (plan §8). Körlemesine öldürmek kullanıcının aktif
/// çalışmasını bozar; bu yüzden karar verebilmesi için <b>tam komut satırı</b> ve
/// parent süreç de gösterilir.
/// </summary>
/// <param name="ProcessId">Süreç kimliği.</param>
/// <param name="Name">Süreç adı (<c>uvx</c>, <c>node</c>).</param>
/// <param name="CommandLine">
/// ★ Tam komut satırı. Oturumdaki kritik bilgi buradan geldi: <c>uvx</c> sürecinin
/// komut satırı onun bir MCP sunucusu olduğunu gösterdi. Okunamazsa <c>null</c>.
/// </param>
/// <param name="ParentProcessId">Parent süreç kimliği; okunamazsa <c>null</c>.</param>
/// <param name="ParentName">Parent süreç adı; okunamazsa <c>null</c>.</param>
/// <param name="LockedPath">Bu sürecin kilitlediği yol.</param>
public sealed record LockingProcess(
    int ProcessId,
    string Name,
    string? CommandLine,
    int? ParentProcessId,
    string? ParentName,
    string LockedPath)
{
    /// <summary>
    /// Kullanıcıya tek satırda gösterilecek açıklama. Komut satırı bilinmiyorsa
    /// bu açıkça yazılır — boş bırakılıp "zararsız bir süreç" izlenimi verilmez.
    /// </summary>
    public string Describe()
    {
        var parent = ParentProcessId is { } parentId
            ? $" · parent: {ParentName ?? "bilinmiyor"} ({parentId})"
            : string.Empty;

        var command = string.IsNullOrWhiteSpace(CommandLine)
            ? "komut satırı okunamadı"
            : CommandLine;

        return $"{Name} ({ProcessId}){parent} · {command}";
    }
}

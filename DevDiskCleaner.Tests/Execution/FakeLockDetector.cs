using DevDiskCleaner.Core.Execution;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>
/// Testlerde kilit tespitinin yerine geçer: gerçek Restart Manager'ı test içinde
/// deterministik kılmak mümkün değil.
/// </summary>
internal sealed class FakeLockDetector : ILockDetector
{
    private readonly IReadOnlyList<LockingProcess> _processes;

    public FakeLockDetector(params LockingProcess[] processes) => _processes = processes;

    /// <summary>Hiç kilit bildirmeyen tespitçi.</summary>
    public static FakeLockDetector None { get; } = new();

    /// <summary>Tek bir sahte kilitleyen süreç bildiren tespitçi.</summary>
    public static FakeLockDetector Locked(string path) => new(
        new LockingProcess(4242, "uvx", "uvx serena start-mcp-server", 1234, "claude", path));

    /// <inheritdoc />
    public IReadOnlyList<LockingProcess> GetLockingProcesses(
        IReadOnlyList<string> paths,
        CancellationToken ct = default)
        => _processes;
}

/// <summary>Testlerde boş alanı sabit döndüren okuyucu.</summary>
internal sealed class FakeFreeSpaceReader : IFreeSpaceReader
{
    private readonly Queue<long?> _values;

    public FakeFreeSpaceReader(params long?[] values) => _values = new Queue<long?>(values);

    /// <inheritdoc />
    public long? TryGetFreeBytes(string path) => _values.Count > 0 ? _values.Dequeue() : null;
}

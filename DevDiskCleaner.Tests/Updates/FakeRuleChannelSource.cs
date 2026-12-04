using DevDiskCleaner.Core.Updates;

namespace DevDiskCleaner.Tests.Updates;

/// <summary>
/// Testler için kanal sahtesi: verilen metni döndürür veya ulaşılamaz davranır.
/// Hiçbir test ağa çıkmaz.
/// </summary>
internal sealed class FakeRuleChannelSource : IRuleChannelSource
{
    private readonly string? _payload;
    private readonly bool _unreachable;

    private FakeRuleChannelSource(string? payload, bool unreachable)
    {
        _payload = payload;
        _unreachable = unreachable;
    }

    public string Location => "https://test.invalid/rules.json";

    public int FetchCount { get; private set; }

    internal static FakeRuleChannelSource Returning(string payload) => new(payload, false);

    internal static FakeRuleChannelSource Unreachable() => new(null, true);

    public Task<string> FetchAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        FetchCount++;

        return _unreachable
            ? throw new RuleChannelUnreachableException(Location, "test: ağ yok")
            : Task.FromResult(_payload!);
    }
}

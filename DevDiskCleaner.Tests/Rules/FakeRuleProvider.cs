using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Rules;

/// <summary>
/// Testler için bellek içi kural kaynağı. Diskten dosya okumaz; böylece testler
/// gerçek kullanıcı kural dosyasından etkilenmez.
/// </summary>
internal sealed class FakeRuleProvider : IRuleProvider
{
    private readonly RuleDocument? _document;
    private readonly RuleFormatException? _failure;

    private FakeRuleProvider(
        string source,
        RuleDocument? document,
        RuleFormatException? failure)
    {
        Source = source;
        _document = document;
        _failure = failure;
    }

    public string Source { get; }

    public static FakeRuleProvider FromJson(string source, string json)
        => new(source, RuleDocumentReader.Parse(json), null);

    public static FakeRuleProvider Missing(string source) => new(source, null, null);

    public static FakeRuleProvider Failing(string source, string reason)
        => new(source, null, new RuleFormatException(source, reason));

    public Task<RuleDocument?> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        return _failure is not null
            ? Task.FromException<RuleDocument?>(_failure)
            : Task.FromResult(_document);
    }
}

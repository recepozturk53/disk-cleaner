namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Kural yüklemede atlanan bir hedef veya reddedilen bir dosya. Sessizce yutulmaz:
/// kullanıcı hangi hedefin neden listede olmadığını görebilmeli.
/// </summary>
/// <param name="Source">Kural kaynağı (<c>"gömülü"</c> veya dosya yolu).</param>
/// <param name="TargetId">İlgili hedefin kimliği; dosya düzeyi hatada <c>null</c>.</param>
/// <param name="Reason">Türkçe, kullanıcıya gösterilebilir sebep.</param>
public sealed record RuleLoadIssue(string Source, string? TargetId, string Reason);

using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Cli;

/// <summary>
/// <c>--paths</c> ile verilen klasörlerden geçici bir kural kümesi kurar (Faz 1
/// davranışının korunması).
/// </summary>
/// <remarks>
/// Bu hedefler yalnızca ölçüm içindir ve kural dosyasına yazılmaz. Silme Faz 3'te
/// gelecek ve yalnızca gerçek kurallardan gelen hedefler için çalışacak: kullanıcının
/// komut satırında verdiği serbest yol silinebilir hedef sayılmaz (plan §3).
/// </remarks>
internal static class AdHocRules
{
    internal static RuleSet FromPaths(IEnumerable<string> paths)
    {
        var targets = new List<CleanupTarget>();
        var issues = new List<RuleLoadIssue>();

        foreach (var path in paths)
        {
            if (!PathExpander.TryExpand(path, out var expanded))
            {
                issues.Add(new RuleLoadIssue("--paths", path, "yol çözümlenemedi"));
                continue;
            }

            targets.Add(new CleanupTarget
            {
                Id = $"adhoc:{expanded}",
                DisplayName = expanded!,
                Category = "Komut satırı (--paths)",
                Risk = RiskLevel.Sensitive,
                SafetyRationale =
                    "Bu hedef bir kuraldan gelmiyor; kullanıcı komut satırında verdi. "
                    + "Yalnızca ölçüm amaçlıdır.",
                Consequence = "Bu hedef silinmez — serbest yol silme yasaktır (plan §3).",
                Method = new CleanupMethod.ClearDirectoryContents(expanded!),
                EnabledByDefault = false
            });
        }

        return new RuleSet(targets, issues);
    }
}

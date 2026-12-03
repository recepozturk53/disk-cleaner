using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;

namespace DevDiskCleaner.Tests.Planning;

/// <summary>
/// Kural kümesi ile <see cref="PathGuard"/> arasındaki köprü. Faz 3'te silme bu
/// kapsamdan geçecek; kuralların guard'ı geçemeyeceği bir yol içermesi şimdi yakalanır.
/// </summary>
public sealed class ScopeIntegrationTests
{
    [Fact]
    public async Task EveryBuiltInTargetPathPassesPathGuard()
    {
        var ruleSet = await new RuleLoader([new BuiltInRules()]).LoadAsync();
        var guard = new PathGuard(PlanBuilder.CreateScope(ruleSet.Targets));

        Assert.All(ruleSet.Targets, target =>
            Assert.All(target.Method.AffectedPaths, path =>
            {
                var deletable = guard.IsDeletable(path, out var reason);

                // Reparse point olan bir hedef bu makinede guard'a takılabilir; bu
                // doğru davranıştır ve kural hatası değildir.
                if (!deletable && reason == "reparse point (junction/symlink)")
                {
                    return;
                }

                Assert.True(deletable, $"{target.Id} → {path}: {reason}");
            }));
    }

    [Fact]
    public async Task PathOutsideRuleScopeIsRejected()
    {
        var ruleSet = await new RuleLoader([new BuiltInRules()]).LoadAsync();
        var guard = new PathGuard(PlanBuilder.CreateScope(ruleSet.Targets));

        // Plan §3: kapsam dışı serbest yol silinemez.
        Assert.False(guard.IsDeletable(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            out _));
    }
}

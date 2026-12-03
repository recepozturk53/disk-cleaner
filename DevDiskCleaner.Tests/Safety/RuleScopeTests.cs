using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Safety;

public sealed class RuleScopeTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void EmptyScopeContainsNothing()
    {
        var scope = new RuleScope([]);

        Assert.False(scope.IsWithinAnyKnownTarget(_temp.Root));
    }

    [Fact]
    public void ContainsRootAndDescendants()
    {
        var root = _temp.CreateDirectory("target");
        var scope = new RuleScope([root]);

        Assert.True(scope.IsWithinAnyKnownTarget(root));
        Assert.True(scope.IsWithinAnyKnownTarget(Path.Combine(root, "a", "b.txt")));
    }

    [Fact]
    public void DoesNotContainPrefixSibling()
    {
        var root = _temp.CreateDirectory("target");
        var scope = new RuleScope([root]);

        Assert.False(scope.IsWithinAnyKnownTarget(root + "-backup"));
    }

    [Fact]
    public void ComparisonIsCaseInsensitive()
    {
        var root = _temp.CreateDirectory("Target");
        var scope = new RuleScope([root]);

        Assert.True(scope.IsWithinAnyKnownTarget(root.ToUpperInvariant()));
    }

    [Fact]
    public void IgnoresBlankRoots()
    {
        var scope = new RuleScope(["", "   "]);

        Assert.False(scope.IsWithinAnyKnownTarget(@"C:\anything"));
        Assert.Empty(scope.Roots);
    }

    [Fact]
    public void NormalizesRootsOnConstruction()
    {
        var root = _temp.CreateDirectory("target");
        var scope = new RuleScope([root + Path.DirectorySeparatorChar]);

        Assert.True(scope.IsWithinAnyKnownTarget(Path.Combine(root, "x")));
        Assert.DoesNotContain(scope.Roots, candidate => candidate.EndsWith(Path.DirectorySeparatorChar));
    }

    [Fact]
    public void RejectsRelativeRoot()
    {
        Assert.Throws<ArgumentException>(() => new RuleScope(["relative\\path"]));
    }
}

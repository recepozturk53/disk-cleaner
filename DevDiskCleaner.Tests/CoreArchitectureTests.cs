using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests;

public class CoreArchitectureTests
{
    [Fact]
    public void CoreDoesNotReferenceWpfAssemblies()
    {
        var references = typeof(RiskLevel).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(references, reference => reference.Name == "PresentationFramework");
        Assert.DoesNotContain(references, reference => reference.Name == "PresentationCore");
    }
}

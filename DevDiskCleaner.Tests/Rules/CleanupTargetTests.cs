using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Rules;

public sealed class CleanupTargetTests
{
    private static CleanupTarget Create(RiskLevel risk, bool enabledByDefault = true) => new()
    {
        Id = "test",
        DisplayName = "Test",
        Category = "Test",
        Risk = risk,
        SafetyRationale = "x",
        Consequence = "y",
        Method = new CleanupMethod.ClearDirectoryContents(@"C:\ddc-test\cache"),
        EnabledByDefault = enabledByDefault
    };

    [Fact]
    public void SensitiveTargetIsNeverSelectedByDefault()
    {
        // Kabul kriteri 7: hassas hedefler varsayılan işaretsizdir; kural dosyası
        // "enabledByDefault": true dese bile.
        Assert.False(Create(RiskLevel.Sensitive).IsSelectedByDefault);
    }

    [Fact]
    public void SensitiveTargetAlwaysNeedsExplicitConsent()
    {
        Assert.True(Create(RiskLevel.Sensitive).NeedsExplicitConsent);
    }

    [Theory]
    [InlineData(RiskLevel.Safe)]
    [InlineData(RiskLevel.Moderate)]
    public void NonSensitiveTargetFollowsEnabledByDefault(RiskLevel risk)
    {
        Assert.True(Create(risk).IsSelectedByDefault);
        Assert.False(Create(risk, enabledByDefault: false).IsSelectedByDefault);
    }
}

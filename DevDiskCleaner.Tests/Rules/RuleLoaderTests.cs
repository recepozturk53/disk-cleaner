using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Tests.Rules;

public sealed class RuleLoaderTests
{
    private const string BasePath = @"C:\ddc-test\cache";

    private static string TargetJson(
        string id = "test.cache",
        string risk = "Safe",
        string? extra = null,
        string path = BasePath) => $$"""
        {
          "schemaVersion": 1,
          "targets": [
            {
              "id": "{{id}}",
              "displayName": "Test önbelleği",
              "category": "Test",
              "risk": "{{risk}}",
              "path": "{{path.Replace("\\", "\\\\")}}",
              "method": { "type": "ClearDirectoryContents" },
              "safetyRationale": "Türetilmiş veri.",
              "consequence": "Yeniden üretilir."{{extra}}
            }
          ]
        }
        """;

    [Fact]
    public async Task LoadsSingleTarget()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson("gömülü", TargetJson())]);

        var ruleSet = await loader.LoadAsync();

        var target = Assert.Single(ruleSet.Targets);
        Assert.Equal("test.cache", target.Id);
        Assert.Equal(RiskLevel.Safe, target.Risk);
        Assert.Empty(ruleSet.Issues);
        Assert.Equal(
            BasePath,
            Assert.IsType<CleanupMethod.ClearDirectoryContents>(target.Method).Path);
    }

    [Fact]
    public async Task MissingSourceIsNotAnError()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson()),
            FakeRuleProvider.Missing("kullanıcı")
        ]);

        var ruleSet = await loader.LoadAsync();

        Assert.Single(ruleSet.Targets);
        Assert.Empty(ruleSet.Issues);
    }

    [Fact]
    public async Task BrokenUserFileDoesNotDiscardBuiltInRules()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson()),
            FakeRuleProvider.Failing("kullanıcı", "geçersiz JSON")
        ]);

        var ruleSet = await loader.LoadAsync();

        Assert.Single(ruleSet.Targets);
        var issue = Assert.Single(ruleSet.Issues);
        Assert.Equal("kullanıcı", issue.Source);
        Assert.Contains("geçersiz JSON", issue.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnsupportedSchemaVersionIsRejected()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson()),
            FakeRuleProvider.FromJson("kullanıcı", """
                { "schemaVersion": 99, "targets": [] }
                """)
        ]);

        var ruleSet = await loader.LoadAsync();

        Assert.Single(ruleSet.Targets);
        var issue = Assert.Single(ruleSet.Issues);
        Assert.Contains("şema sürümü", issue.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UserRuleCanAddTarget()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson()),
            FakeRuleProvider.FromJson("kullanıcı", TargetJson(id: "user.cache"))
        ]);

        var ruleSet = await loader.LoadAsync();

        Assert.Equal(2, ruleSet.Targets.Count);
        Assert.Contains(ruleSet.Targets, target => target.Id == "user.cache");
    }

    [Fact]
    public async Task UserRuleCanDisableBuiltInTarget()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson()),
            FakeRuleProvider.FromJson("kullanıcı", """
                {
                  "schemaVersion": 1,
                  "targets": [ { "id": "test.cache", "enabled": false } ]
                }
                """)
        ]);

        var ruleSet = await loader.LoadAsync();

        Assert.Empty(ruleSet.Targets);
    }

    [Fact]
    public async Task UserRuleCannotLowerRiskLevel()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson(risk: "Sensitive")),
            FakeRuleProvider.FromJson("kullanıcı", TargetJson(risk: "Safe"))
        ]);

        var ruleSet = await loader.LoadAsync();

        var target = Assert.Single(ruleSet.Targets);
        Assert.Equal(RiskLevel.Sensitive, target.Risk);

        var issue = Assert.Single(ruleSet.Issues);
        Assert.Equal("test.cache", issue.TargetId);
        Assert.Contains("düşürülemez", issue.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UserRuleCanRaiseRiskLevel()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson(risk: "Safe")),
            FakeRuleProvider.FromJson("kullanıcı", TargetJson(risk: "Sensitive"))
        ]);

        var ruleSet = await loader.LoadAsync();

        var target = Assert.Single(ruleSet.Targets);
        Assert.Equal(RiskLevel.Sensitive, target.Risk);
        Assert.Empty(ruleSet.Issues);
    }

    [Fact]
    public async Task TargetWithoutSafetyTextsIsSkipped()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson("gömülü", """
            {
              "schemaVersion": 1,
              "targets": [
                {
                  "id": "no.texts",
                  "displayName": "Metinsiz",
                  "category": "Test",
                  "risk": "Safe",
                  "path": "C:\\ddc-test\\cache",
                  "method": { "type": "ClearDirectoryContents" }
                }
              ]
            }
            """)]);

        var ruleSet = await loader.LoadAsync();

        Assert.Empty(ruleSet.Targets);
        var issue = Assert.Single(ruleSet.Issues);
        Assert.Contains("safetyRationale", issue.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TargetWithoutIdIsSkipped()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson("gömülü", """
            { "schemaVersion": 1, "targets": [ { "displayName": "Kimliksiz" } ] }
            """)]);

        var ruleSet = await loader.LoadAsync();

        Assert.Empty(ruleSet.Targets);
        Assert.Contains(ruleSet.Issues, issue => issue.Reason.Contains("kimliği", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnknownRiskLevelIsSkipped()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson("gömülü", TargetJson(risk: "Harmless"))]);

        var ruleSet = await loader.LoadAsync();

        Assert.Empty(ruleSet.Targets);
        Assert.Contains(ruleSet.Issues, issue => issue.Reason.Contains("risk seviyesi", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnknownMethodTypeIsSkipped()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson("gömülü", """
            {
              "schemaVersion": 1,
              "targets": [
                {
                  "id": "bad.method",
                  "displayName": "Bozuk yöntem",
                  "category": "Test",
                  "risk": "Safe",
                  "path": "C:\\ddc-test\\cache",
                  "method": { "type": "FormatDrive" },
                  "safetyRationale": "x",
                  "consequence": "y"
                }
              ]
            }
            """)]);

        var ruleSet = await loader.LoadAsync();

        Assert.Empty(ruleSet.Targets);
        Assert.Contains(ruleSet.Issues, issue => issue.Reason.Contains("method.type", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnresolvableEnvironmentVariableSkipsTarget()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson(
            "gömülü",
            TargetJson(path: "%DDC_TEST_UNDEFINED_VAR%\\cache"))]);

        var ruleSet = await loader.LoadAsync();

        // Çözülemeyen değişken göreli yola dönüşür ve çalışma dizinine göre çözülür;
        // bu yüzden hedef hiç listelenmez.
        Assert.Empty(ruleSet.Targets);
        Assert.Contains(ruleSet.Issues, issue => issue.Reason.Contains("çözümlenemedi", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InvalidUpdateKeepsPreviousValidTarget()
    {
        var loader = new RuleLoader([
            FakeRuleProvider.FromJson("gömülü", TargetJson()),
            FakeRuleProvider.FromJson("kullanıcı", """
                {
                  "schemaVersion": 1,
                  "targets": [ { "id": "test.cache", "risk": "Nonsense" } ]
                }
                """)
        ]);

        var ruleSet = await loader.LoadAsync();

        var target = Assert.Single(ruleSet.Targets);
        Assert.Equal(RiskLevel.Safe, target.Risk);
        Assert.Single(ruleSet.Issues);
    }

    [Fact]
    public async Task ToolCommandKeepsFallbackAndMeasuredPath()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson("gömülü", """
            {
              "schemaVersion": 1,
              "targets": [
                {
                  "id": "tool.cache",
                  "displayName": "Araç önbelleği",
                  "category": "Test",
                  "risk": "Safe",
                  "path": "C:\\ddc-test\\cache",
                  "method": { "type": "ToolCommand", "exe": "uv", "args": "cache clean" },
                  "fallback": { "type": "ClearDirectoryContents" },
                  "blockingProcesses": ["uv", "uvx"],
                  "safetyRationale": "x",
                  "consequence": "y"
                }
              ]
            }
            """)]);

        var ruleSet = await loader.LoadAsync();

        var target = Assert.Single(ruleSet.Targets);
        var method = Assert.IsType<CleanupMethod.ToolCommand>(target.Method);
        Assert.Equal("uv", method.Exe);
        Assert.Equal("cache clean", method.Arguments);
        Assert.Equal(BasePath, method.MeasuredPath);
        Assert.IsType<CleanupMethod.ClearDirectoryContents>(method.Fallback);
        Assert.Equal(["uv", "uvx"], target.BlockingProcesses);
    }

    [Fact]
    public async Task CancellationIsHonoured()
    {
        var loader = new RuleLoader([FakeRuleProvider.FromJson("gömülü", TargetJson())]);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => loader.LoadAsync(cancellation.Token));
    }
}

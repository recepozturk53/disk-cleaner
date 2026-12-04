using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Tests.Infrastructure;

namespace DevDiskCleaner.Tests.Execution;

/// <summary>Günlüğün testleri (plan §8 adım 5).</summary>
public sealed class ExecutionJournalTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();

    [Fact]
    public async Task Yazilan_kayit_geri_okunur()
    {
        var journal = new ExecutionJournal(_temp.Combine("journal.jsonl"));

        await journal.AppendAsync(new TargetExecutionResult(
            CleanupSelectionTests.Target("npm.cache", RiskLevel.Safe),
            CleanupOutcome.Succeeded,
            4096,
            12,
            0));

        var entries = await journal.ReadAllAsync();

        var entry = Assert.Single(entries);
        Assert.Equal("npm.cache", entry.TargetId);
        Assert.Equal("Succeeded", entry.Outcome);
        Assert.Equal(4096, entry.FreedBytes);
        Assert.Equal(12, entry.DeletedFileCount);
        Assert.Null(journal.LastError);
    }

    [Fact]
    public async Task Kayitlar_uzerine_yazilmaz_eklenir()
    {
        var journal = new ExecutionJournal(_temp.Combine("journal.jsonl"));

        for (var index = 0; index < 3; index++)
        {
            await journal.AppendAsync(new TargetExecutionResult(
                CleanupSelectionTests.Target($"target.{index}", RiskLevel.Safe),
                CleanupOutcome.Succeeded,
                index,
                1,
                0));
        }

        var entries = await journal.ReadAllAsync();

        // Append-only: geçmiş hiçbir koşulda kaybolmaz.
        Assert.Equal(3, entries.Count);
        Assert.Equal(["target.0", "target.1", "target.2"], entries.Select(entry => entry.TargetId));
    }

    [Fact]
    public async Task Guard_reddi_de_gunluge_yazilir()
    {
        var journal = new ExecutionJournal(_temp.Combine("journal.jsonl"));

        await journal.AppendAsync(TargetExecutionResult.Blocked(
            CleanupSelectionTests.Target("suspicious", RiskLevel.Safe),
            "korunan sistem klasörü"));

        var entry = Assert.Single(await journal.ReadAllAsync());

        // Başarısız iş de kayıt değeri taşır: kullanıcı neden silinmediğini görmeli.
        Assert.Equal("BlockedByGuard", entry.Outcome);
        Assert.Equal("korunan sistem klasörü", entry.Detail);
        Assert.Equal(0, entry.FreedBytes);
    }

    [Fact]
    public async Task Bozuk_satir_gecmisin_tamamini_okunamaz_yapmaz()
    {
        var path = _temp.Combine("journal.jsonl");
        var journal = new ExecutionJournal(path);

        await journal.AppendAsync(new TargetExecutionResult(
            CleanupSelectionTests.Target("good", RiskLevel.Safe),
            CleanupOutcome.Succeeded,
            1,
            1,
            0));

        await File.AppendAllTextAsync(path, "{bozuk json" + Environment.NewLine);

        await journal.AppendAsync(new TargetExecutionResult(
            CleanupSelectionTests.Target("also-good", RiskLevel.Safe),
            CleanupOutcome.Succeeded,
            2,
            1,
            0));

        var entries = await journal.ReadAllAsync();

        Assert.Equal(["good", "also-good"], entries.Select(entry => entry.TargetId));
    }

    [Fact]
    public async Task Yazilamayan_gunluk_istisna_firlatmaz()
    {
        // Yol bir dosyanın altını gösteriyor: klasör oluşturulamaz.
        var blocker = _temp.CreateFile("blocker", 8);
        var journal = new ExecutionJournal(Path.Combine(blocker, "journal.jsonl"));

        await journal.AppendAsync(new TargetExecutionResult(
            CleanupSelectionTests.Target("npm.cache", RiskLevel.Safe),
            CleanupOutcome.Succeeded,
            1024,
            1,
            0));

        // Günlük yazılamaması silmeyi iptal etmez; disk dolu olabilir — ki bu
        // uygulamanın kullanılma sebebidir.
        Assert.NotNull(journal.LastError);
    }

    [Fact]
    public async Task Olmayan_gunluk_bos_liste_dondurur()
    {
        var journal = new ExecutionJournal(_temp.Combine("missing.jsonl"));

        Assert.Empty(await journal.ReadAllAsync());
    }

    public void Dispose() => _temp.Dispose();
}

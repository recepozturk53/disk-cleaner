using DevDiskCleaner.Core.Execution;

namespace DevDiskCleaner.Tests.Detectors;

/// <summary>
/// Sahte komut çalıştırıcı: testler gerçek <c>docker</c> veya <c>uv</c> çağırmadan
/// deterministik kalır (plan §10 — testler makinenin kurulu araçlarına bağlı olmaz).
/// </summary>
internal sealed class FakeCommandRunner : ICommandRunner
{
    private readonly Dictionary<string, CommandResult> _responses = new(StringComparer.Ordinal);

    /// <summary>Çalıştırılan komutlar, sırayla: <c>"exe args"</c>.</summary>
    internal List<string> Invocations { get; } = [];

    /// <summary>Eşleşmeyen komut için dönecek sonuç.</summary>
    internal CommandResult Default { get; set; } = new(false, 1, "tanımsız komut");

    /// <summary>
    /// Argümanları verilen metni <b>içeren</b> komut için cevap tanımlar.
    /// </summary>
    internal FakeCommandRunner When(string argumentsContain, CommandResult result)
    {
        _responses[argumentsContain] = result;
        return this;
    }

    /// <summary>Başarılı sonuç kısayolu.</summary>
    internal FakeCommandRunner WhenOk(string argumentsContain, string standardOutput)
        => When(argumentsContain, new CommandResult(true, 0, standardOutput, standardOutput));

    /// <inheritdoc />
    public Task<CommandResult> RunAsync(
        string exe,
        string arguments,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Invocations.Add($"{exe} {arguments}".Trim());

        foreach (var (pattern, result) in _responses)
        {
            if (arguments.Contains(pattern, StringComparison.Ordinal))
            {
                return Task.FromResult(result);
            }
        }

        return Task.FromResult(Default);
    }
}

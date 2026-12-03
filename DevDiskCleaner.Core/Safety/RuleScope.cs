namespace DevDiskCleaner.Core.Safety;

/// <summary>
/// <see cref="IRuleScope"/>'un değişmez (immutable) uygulaması. Kökler kuruluşta
/// normalleştirilir; böylece her karşılaştırmada yeniden hesaplanmaz.
/// </summary>
/// <remarks>
/// Testlerde kapsam her zaman geçici bir test ağacıyla sınırlanır (plan §10):
/// gerçek sistem yolları hiçbir testte kapsama alınmaz.
/// </remarks>
public sealed class RuleScope : IRuleScope
{
    private readonly string[] _roots;

    /// <param name="roots">
    /// İzin verilen kökler. Boş/boşluk girdiler yok sayılır. Göreli yol verilirse
    /// <see cref="ArgumentException"/> fırlatılır: göreli yol çalışma dizinine göre
    /// çözülür ve kapsamı öngörülemez hale getirir.
    /// </param>
    public RuleScope(IEnumerable<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);

        var normalized = new List<string>();

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            if (!Path.IsPathFullyQualified(root))
            {
                throw new ArgumentException(
                    $"Kural kökü tam yol olmalı: '{root}'",
                    nameof(roots));
            }

            normalized.Add(Normalize(root));
        }

        _roots = [.. normalized];
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Roots => _roots;

    /// <inheritdoc />
    public bool IsWithinAnyKnownTarget(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        var candidate = Normalize(fullPath);

        foreach (var root in _roots)
        {
            if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Kardeş yol tuzağı: "target-backup" yolu "target" ile başlar ama altında
            // değildir. Bu yüzden ayırıcı karakterin varlığı da kontrol edilir.
            if (candidate.Length > root.Length
                && candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && candidate[root.Length] == Path.DirectorySeparatorChar)
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);

        return full.Length > 3
            ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : full;
    }
}

namespace DevDiskCleaner.Core.Safety;

/// <summary>
/// Silinmesine izin verilen yol kökleri. Plan §3: serbest yol silmek yasaktır —
/// kullanıcı elle yol giremez, yalnızca tespit edilmiş hedeflerden seçer.
/// </summary>
public interface IRuleScope
{
    /// <summary>İzin verilen kökler, normalleştirilmiş tam yollar olarak.</summary>
    IReadOnlyList<string> Roots { get; }

    /// <summary>
    /// Verilen tam yol, izin verilen köklerden birinin kendisi veya altında mı?
    /// Yol normalleştirilmiş (<c>Path.GetFullPath</c> uygulanmış) gelmelidir.
    /// </summary>
    bool IsWithinAnyKnownTarget(string fullPath);
}

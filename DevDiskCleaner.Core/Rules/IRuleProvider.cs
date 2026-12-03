namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Kural kaynağı: gömülü varsayılanlar, kullanıcı dosyası veya test sahtesi.
/// </summary>
public interface IRuleProvider
{
    /// <summary>Kaynağın kullanıcıya gösterilen adı (<c>"gömülü"</c> veya dosya yolu).</summary>
    string Source { get; }

    /// <summary>
    /// Ham kural belgesini okur. Kaynak yoksa <c>null</c> döner — bu bir hata değil,
    /// kullanıcı kural dosyası olmayabilir.
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    /// <exception cref="RuleFormatException">Kaynak var ama okunamadı/ayrıştırılamadı.</exception>
    Task<RuleDocument?> ReadAsync(CancellationToken ct = default);
}

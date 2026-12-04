namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Kural kanalından ham zarf metnini getirir (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// Ayrı bir arayüz olmasının sebebi testler: güncelleme mantığı (imza, geri alma
/// koruması, önbellek yazımı) ağ erişimi olmadan sınanabilmeli. Kuralların disk
/// silme davranışını belirlediği bir uygulamada bu mantığın testi internete
/// bağlı olamaz.
/// </remarks>
public interface IRuleChannelSource
{
    /// <summary>Kanalın kullanıcıya gösterilen adresi.</summary>
    string Location { get; }

    /// <summary>
    /// Zarfın ham metnini indirir.
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    /// <returns>Ham JSON metni.</returns>
    /// <exception cref="RuleChannelUnreachableException">Kanala ulaşılamadı.</exception>
    Task<string> FetchAsync(CancellationToken ct = default);
}

namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Kural kanalına ulaşılamadı: ağ hatası, zaman aşımı veya HTTP hata kodu.
/// </summary>
/// <remarks>
/// Bu bir "güncelleme yok" durumu <b>değildir</b>; <see cref="RuleUpdateStatus.Unreachable" />
/// olarak bildirilir ve kullanıcıya uyarı gösterilir.
/// </remarks>
public sealed class RuleChannelUnreachableException : Exception
{
    /// <param name="location">Ulaşılamayan kanal adresi.</param>
    /// <param name="reason">Türkçe, kullanıcıya gösterilebilir sebep.</param>
    /// <param name="innerException">Asıl hata; yoksa <c>null</c>.</param>
    public RuleChannelUnreachableException(
        string location,
        string reason,
        Exception? innerException = null)
        : base($"Kural kanalına ulaşılamadı ({location}): {reason}", innerException)
    {
        Location = location;
        Reason = reason;
    }

    /// <summary>Ulaşılamayan kanal adresi.</summary>
    public string Location { get; }

    /// <summary>Türkçe sebep.</summary>
    public string Reason { get; }
}

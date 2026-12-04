namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Bir kural güncelleme denemesinin sonucu ve Türkçe açıklaması (plan §11, Faz 6).
/// </summary>
/// <param name="Status">Sonuç türü.</param>
/// <param name="Message">Kullanıcıya gösterilebilir Türkçe açıklama.</param>
/// <param name="PublishedAt">Kabul edilen veya reddedilen belgenin yayın zamanı; bilinmiyorsa <c>null</c>.</param>
public sealed record RuleUpdateResult(
    RuleUpdateStatus Status,
    string Message,
    DateTimeOffset? PublishedAt = null)
{
    /// <summary>Önbellek değişti mi — değiştiyse kuralların yeniden yüklenmesi gerekir.</summary>
    public bool CacheChanged => Status == RuleUpdateStatus.Updated;

    /// <summary>
    /// Kullanıcıya uyarı olarak gösterilmeli mi. "Güncelleme yok" sessiz geçer;
    /// "doğrulayamadım" geçmez.
    /// </summary>
    public bool IsWarning => Status is RuleUpdateStatus.Unreachable
        or RuleUpdateStatus.SignatureRejected
        or RuleUpdateStatus.Rollback
        or RuleUpdateStatus.CacheWriteFailed;
}

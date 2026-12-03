namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Birleştirilmiş, doğrulanmış kural kümesi ve yükleme sırasında atlananlar.
/// </summary>
/// <param name="Targets">Kullanılabilir hedefler; kategori ve ada göre sıralı.</param>
/// <param name="Issues">
/// Atlanan hedefler ve reddedilen dosyalar. Boş olmayan liste UI'da gösterilir —
/// "hedef yok" ile "hedef okunamadı" karıştırılmaz.
/// </param>
public sealed record RuleSet(IReadOnlyList<CleanupTarget> Targets, IReadOnlyList<RuleLoadIssue> Issues)
{
    /// <summary>Hiç hedefi olmayan boş küme.</summary>
    public static RuleSet Empty { get; } = new([], []);
}

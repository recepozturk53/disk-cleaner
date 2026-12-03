namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Bir kural kaynağı var ama kullanılamıyor: bozuk JSON, desteklenmeyen şema sürümü.
/// </summary>
/// <remarks>
/// Yutulup "hedef yok" sayılmaz. Bozuk bir kullanıcı dosyası yüzünden gömülü
/// kuralların da kaybolması kullanıcıyı yanıltır; <see cref="RuleLoader"/> bu hatayı
/// bir <see cref="RuleLoadIssue"/>'ya çevirir ve diğer kaynaklarla devam eder.
/// </remarks>
public sealed class RuleFormatException : Exception
{
    /// <param name="source">Kural kaynağı adı.</param>
    /// <param name="reason">Türkçe, kullanıcıya gösterilebilir sebep.</param>
    /// <param name="innerException">Varsa asıl hata.</param>
    public RuleFormatException(string source, string reason, Exception? innerException = null)
        : base($"Kural kaynağı okunamadı ({source}): {reason}", innerException)
    {
        RuleSource = source;
        Reason = reason;
    }

    /// <summary>
    /// Kural kaynağı adı. <c>Exception.Source</c> (hatanın çıktığı derleme) ile
    /// karışmaması için ayrı adlandırıldı.
    /// </summary>
    public string RuleSource { get; }

    /// <summary>Ret sebebi.</summary>
    public string Reason { get; }
}

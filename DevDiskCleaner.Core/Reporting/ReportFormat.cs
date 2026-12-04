namespace DevDiskCleaner.Core.Reporting;

/// <summary>
/// Dışa aktarılan raporun biçimi (plan §11, Faz 5).
/// </summary>
public enum ReportFormat
{
    /// <summary>
    /// Düz metin: panoya kopyalanıp forum veya hata kaydına yapıştırmak için.
    /// Varsayılan.
    /// </summary>
    PlainText,

    /// <summary>Markdown tablo: issue ve PR açıklamalarında okunabilir kalır.</summary>
    Markdown,

    /// <summary>
    /// JSON: başka araçların işlemesi için. Sayılar <b>ham bayt</b> olarak yazılır;
    /// biçimlenmiş metin değil, çünkü makine okuyucusu yuvarlanmış değeri yeniden
    /// toplayamaz.
    /// </summary>
    Json
}

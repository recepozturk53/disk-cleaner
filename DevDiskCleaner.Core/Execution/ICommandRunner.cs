namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Dış bir aracı çalıştırıp çıktısını okuyan bileşen.
/// </summary>
/// <remarks>
/// Detector'lar (plan §5) araç durumunu sormak için gerçek süreç başlatır:
/// <c>docker info</c>, <c>docker volume ls</c>. Bu arayüz testlerin gerçek
/// <c>docker</c> veya <c>uv</c> çağırmadan deterministik çalışmasını sağlar —
/// plan §10: testler makinenin kurulu araçlarına bağlı olmaz.
/// </remarks>
public interface ICommandRunner
{
    /// <summary>
    /// Komutu çalıştırır. Komut bulunamaz, hata verir veya süreyi aşarsa
    /// <see cref="CommandResult.Succeeded"/> <c>false</c> olur; istisna fırlamaz.
    /// </summary>
    /// <param name="exe">Çalıştırılacak program.</param>
    /// <param name="arguments">Boşlukla ayrılmış argümanlar; kabuk kullanılmaz.</param>
    /// <param name="timeout">Süre sınırı; verilmezse çağrılanın varsayılanı.</param>
    /// <param name="ct">İptal belirteci.</param>
    Task<CommandResult> RunAsync(
        string exe,
        string arguments,
        TimeSpan? timeout = null,
        CancellationToken ct = default);
}

using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Detectors;

/// <summary>
/// "Bu makinede bu araç var mı, hangi sürümü/hangi verisi kullanımda?" sorusunu
/// cevaplayan bileşen (plan §5).
/// </summary>
/// <remarks>
/// <para>
/// Plan §5: uygulamayı "klasör silen script"ten ayıran kısım budur. Hedefleri bulmak
/// kolaydır; <b>hangisinin kullanımda olduğunu</b> tespit etmek değerli olan.
/// </para>
/// <para>
/// ★ Detector hiçbir şey silmez ve hiçbir şeyi değiştirmez. Yalnızca okur: dosya,
/// yapılandırma, araç komutu çıktısı. Silme kararı kullanıcıya, silme işi
/// <c>Execution</c> katmanına aittir.
/// </para>
/// <para>
/// Bir detector asla istisna fırlatmamalıdır: okunamayan durum
/// <see cref="DetectionResult.Unavailable"/> ile bildirilir, çünkü tek bir aracın
/// okunamaması tüm taramayı durdurmamalı (plan §4 hata toleransı).
/// </para>
/// </remarks>
public interface IToolDetector
{
    /// <summary>
    /// Kural dosyasındaki <c>detector</c> alanının değeri (<c>"AndroidSdk"</c>,
    /// <c>"Docker"</c>). Büyük/küçük harf duyarsız eşleşir.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Hedefi inceler ve sonucu döndürür. Uzun sürebilir (araç komutu çalıştırır),
    /// bu yüzden iptal edilebilir.
    /// </summary>
    /// <param name="target">İncelenecek hedef.</param>
    /// <param name="ct">İptal belirteci.</param>
    Task<DetectionResult> DetectAsync(CleanupTarget target, CancellationToken ct = default);
}

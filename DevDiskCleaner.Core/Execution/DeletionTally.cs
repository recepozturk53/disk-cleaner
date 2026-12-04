namespace DevDiskCleaner.Core.Execution;

/// <summary>
/// Silme işleminin sayaçları: ne silindi, ne silinemedi. İş parçacığı güvenli
/// değildir; tek hedef sıralı silindiği için gerek yoktur.
/// </summary>
public sealed class DeletionTally
{
    /// <summary>Gerçekten silinen dosyaların fiziksel boyut toplamı.</summary>
    public long FreedBytes { get; private set; }

    /// <summary>Silinen dosya sayısı.</summary>
    public int DeletedFiles { get; private set; }

    /// <summary>Silinemeyen dosya sayısı.</summary>
    public int FailedFiles { get; private set; }

    /// <summary>
    /// İlk hatanın kullanıcıya gösterilebilir mesajı. Sonraki hatalar üzerine
    /// yazmaz: kullanıcıya yüzlerce aynı mesaj değil, sayı ve bir örnek gösterilir.
    /// </summary>
    public string? FirstError { get; private set; }

    /// <summary>Hiç iş yapılmadı mı?</summary>
    public bool IsEmpty => DeletedFiles == 0 && FailedFiles == 0;

    /// <summary>Başarılı silmeyi kaydeder.</summary>
    /// <param name="allocatedBytes">Silinen dosyanın fiziksel boyutu.</param>
    public void RecordDeleted(long allocatedBytes)
    {
        FreedBytes += allocatedBytes;
        DeletedFiles++;
    }

    /// <summary>Başarısız silmeyi kaydeder.</summary>
    /// <param name="message">Hata mesajı.</param>
    public void RecordFailed(string message)
    {
        FailedFiles++;
        FirstError ??= message;
    }

    /// <summary>
    /// Başka bir sayacın sonuçlarını bu sayaca ekler. Tek hedef birden fazla parça
    /// hâlinde silindiğinde (tek tek onaylanan öğeler) kullanılır.
    /// </summary>
    /// <param name="other">Eklenecek sayaç.</param>
    /// <remarks>
    /// İlk hata korunur: kullanıcıya yüzlerce aynı mesaj değil, sayı ve bir örnek
    /// gösterilir.
    /// </remarks>
    public void Absorb(DeletionTally other)
    {
        ArgumentNullException.ThrowIfNull(other);

        FreedBytes += other.FreedBytes;
        DeletedFiles += other.DeletedFiles;
        FailedFiles += other.FailedFiles;
        FirstError ??= other.FirstError;
    }

    /// <summary>
    /// Sayaçları sonuca çevirir: hiç hata yoksa başarı, bir kısmı silinemediyse
    /// kısmi başarı, hiçbir şey silinemediyse hata.
    /// </summary>
    public CleanupOutcome ToOutcome() => (DeletedFiles, FailedFiles) switch
    {
        (0, 0) => CleanupOutcome.Succeeded,
        (_, 0) => CleanupOutcome.Succeeded,
        (0, _) => CleanupOutcome.Failed,
        _ => CleanupOutcome.PartiallySucceeded
    };
}

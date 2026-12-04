namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// İmzalı kural zarfını doğrular (plan §11, Faz 6).
/// </summary>
public interface IRuleSignatureVerifier
{
    /// <summary>
    /// Zarfın imzasını denetler. İstisna fırlatmaz: bozuk girdi bir sonuçtur, hata değil.
    /// </summary>
    /// <param name="envelope">Doğrulanacak zarf.</param>
    /// <returns>Doğrulama sonucu; yalnızca <see cref="SignatureVerdict.Valid" /> kullanıma izin verir.</returns>
    SignatureVerdict Verify(SignedRuleEnvelope envelope);
}

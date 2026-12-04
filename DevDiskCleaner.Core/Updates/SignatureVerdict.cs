namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// İmza doğrulamasının sonucu (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// ★ "Geçerli değil" ile "doğrulayamadım" ayrı tutulur. Tarama tarafındaki
/// <c>ScanStatus</c> ile aynı gerekçe: belirsizliği başarısızlık gibi göstermek
/// kullanıcıyı yanıltır, başarı gibi göstermek ise tehlikelidir. İkisi de belgeyi
/// kullanmamaya yol açar, ama kullanıcıya farklı şey söylenir.
/// </remarks>
public enum SignatureVerdict
{
    /// <summary>İmza anahtarla doğrulandı; belge yolda değiştirilmemiş.</summary>
    Valid,

    /// <summary>Zarf eksik veya bozuk (payload/signature/keyId yok, sürüm tanınmıyor).</summary>
    Malformed,

    /// <summary>İmza anahtara göre geçersiz: belge değiştirilmiş veya yanlış anahtarla imzalanmış.</summary>
    Invalid,

    /// <summary><see cref="SignedRuleEnvelope.KeyId" /> tanınmıyor; doğrulayacak açık anahtar yok.</summary>
    UnknownKey
}

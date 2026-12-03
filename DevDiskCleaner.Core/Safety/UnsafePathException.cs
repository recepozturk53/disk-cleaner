namespace DevDiskCleaner.Core.Safety;

/// <summary>
/// Bir yolun silinmesi <see cref="PathGuard"/> tarafından reddedildiğinde fırlatılır.
/// Yakalanıp yutulmaz: bu istisna "yanlış yolu silmek üzereydik" demektir ve
/// yürütmenin o hedefi atlaması gerekir.
/// </summary>
public sealed class UnsafePathException : Exception
{
    /// <param name="path">Reddedilen yol, kullanıcının/kuralın verdiği hâliyle.</param>
    /// <param name="reason">Türkçe, kullanıcıya gösterilebilir ret sebebi.</param>
    public UnsafePathException(string path, string reason)
        : base($"Güvensiz yol reddedildi: '{path}' — {reason}")
    {
        Path = path;
        Reason = reason;
    }

    /// <summary>Reddedilen yol, normalleştirilmeden önceki hâli.</summary>
    public string Path { get; }

    /// <summary>Ret sebebi; günlüğe ve kullanıcı arayüzüne aynen yazılabilir.</summary>
    public string Reason { get; }
}

using System.Text;

namespace DevDiskCleaner.Core.Elevation;

/// <summary>
/// Adlandırılmış kanalın satır temelli protokolü (plan §9).
/// </summary>
/// <remarks>
/// <para>
/// Protokol kasıtlı olarak basit: tek satır JSON istek → tek satır JSON yanıt → kanal
/// kapanır. Karmaşık çerçeveleme yok, çünkü kanalın iki ucu da bizim ve mesaj tek.
/// </para>
/// <para>
/// ★ Okuma <b>sınırlı</b>: <see cref="MaxMessageBytes" />'tan uzun satır reddedilir.
/// Yükseltilmiş süreç, karşı taraf durmadan veri yazarsa belleği tükenene kadar
/// okumamalı.
/// </para>
/// <para>
/// Kodlama UTF-8, satır sonu <c>\n</c>. <see cref="StreamReader" />/<c>StreamWriter</c>
/// yerine elle okuyoruz ki boyut sınırı gerçekten uygulanabilsin.
/// </para>
/// </remarks>
public static class ElevationPipe
{
    /// <summary>Kanalda kabul edilen en uzun mesaj (64 KiB).</summary>
    public const int MaxMessageBytes = 64 * 1024;

    /// <summary>
    /// Yükseltilmiş süreç bu önekle başlayan bir kanal adı bekler; adın geri kalanı
    /// her çağrıda yeniden üretilen rastgele bir GUID'dir (tahmin edilemez ad).
    /// </summary>
    public const string NamePrefix = "DevDiskCleaner.Elevation.";

    /// <summary>Yeni, tahmin edilemez bir kanal adı üretir.</summary>
    public static string CreateName() => NamePrefix + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Kanal adının bizim ürettiğimiz biçimde olup olmadığını denetler. Yardımcı
    /// süreç komut satırından gelen adı bununla süzer: kanal adı yolun kendisi
    /// olmasa da, keyfi bir ada bağlanmaması gerekir.
    /// </summary>
    /// <param name="name">Denetlenecek kanal adı.</param>
    public static bool IsValidName(string? name)
    {
        if (name is null || !name.StartsWith(NamePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = name[NamePrefix.Length..];

        return suffix.Length == 32 && suffix.All(char.IsAsciiHexDigit);
    }

    /// <summary>
    /// Tek satır mesaj yazar ve akışı boşaltır.
    /// </summary>
    /// <param name="stream">Kanal akışı.</param>
    /// <param name="message">Gönderilecek satır (içinde <c>\n</c> olmamalı).</param>
    /// <param name="ct">İptal belirteci.</param>
    public static async Task WriteMessageAsync(Stream stream, string message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(message);

        var bytes = Encoding.UTF8.GetBytes(message + "\n");

        if (bytes.Length > MaxMessageBytes)
        {
            throw new InvalidOperationException(
                $"Kanal mesajı çok uzun: {bytes.Length} bayt, sınır {MaxMessageBytes}.");
        }

        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Tek satır mesaj okur. Akış kapanır, sınır aşılır veya satır sonu hiç gelmezse
    /// <c>null</c> döner — çağıran bunu "mesaj yok" olarak işler ve reddeder.
    /// </summary>
    /// <param name="stream">Kanal akışı.</param>
    /// <param name="ct">İptal belirteci.</param>
    public static async Task<string?> ReadMessageAsync(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var buffer = new byte[4096];
        using var accumulated = new MemoryStream();

        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);

            if (read == 0)
            {
                // Akış kapandı: satır sonu gelmediyse mesaj yarımdır, kabul edilmez.
                break;
            }

            for (var index = 0; index < read; index++)
            {
                if (buffer[index] == (byte)'\n')
                {
                    accumulated.Write(buffer, 0, index);

                    return Encoding.UTF8.GetString(accumulated.ToArray());
                }
            }

            accumulated.Write(buffer, 0, read);

            if (accumulated.Length > MaxMessageBytes)
            {
                // ★ Sınırsız okuma yok: kötü niyetli veya bozuk karşı taraf
                // yükseltilmiş sürecin belleğini tüketemez.
                return null;
            }
        }

        return null;
    }
}

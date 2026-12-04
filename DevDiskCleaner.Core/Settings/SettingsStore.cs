using System.Text;
using System.Text.Json;

namespace DevDiskCleaner.Core.Settings;

/// <summary>
/// Ayarları diskte tutar (plan §11, Faz 5).
/// </summary>
/// <remarks>
/// <para>
/// ★ Yükleme <b>hiçbir koşulda</b> istisna fırlatmaz: bozuk bir ayar dosyası
/// uygulamayı açılmaz hale getirmemeli. Dosya okunamazsa varsayılanlar kullanılır ve
/// sebep <see cref="LastError" />'da bildirilir — sessizce yutulmaz, çünkü kullanıcı
/// kaydettiği ayarın neden uygulanmadığını bilmeli.
/// </para>
/// <para>
/// Konum <c>%APPDATA%</c> (roaming): ayar kullanıcıya ait bir tercih, makineye özgü
/// değil. Günlük (journal) ise <c>%LOCALAPPDATA%</c>'da durur — o makinede ne
/// silindiğinin kaydı ve başka makineye taşınması yanıltıcı olur.
/// </para>
/// </remarks>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string _path;

    /// <param name="path">Ayar dosyasının yolu.</param>
    public SettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        _path = path;
    }

    /// <summary>Varsayılan konum: <c>%APPDATA%\DevDiskCleaner\settings.json</c>.</summary>
    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DevDiskCleaner",
        "settings.json");

    /// <summary>Varsayılan konumu kullanan depo.</summary>
    public static SettingsStore CreateDefault() => new(DefaultPath);

    /// <summary>Ayar dosyasının yolu.</summary>
    public string FilePath => _path;

    /// <summary>
    /// Son okuma veya yazma hatası; yoksa <c>null</c>. UI bunu uyarı olarak gösterir.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Ayarları yükler. Dosya yoksa, bozuksa veya okunamazsa varsayılanları döndürür.
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        LastError = null;

        if (!File.Exists(_path))
        {
            return AppSettings.Default;
        }

        try
        {
            var json = await File.ReadAllTextAsync(_path, ct).ConfigureAwait(false);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);

            if (loaded is null)
            {
                LastError = "Ayar dosyası boş; varsayılanlar kullanıldı.";

                return AppSettings.Default;
            }

            if (loaded.Version != AppSettings.CurrentVersion)
            {
                // İleri bir sürümün alanlarını yanlış yorumlamak, kullanıcının
                // beklemediği bir davranış demek.
                LastError = $"Ayar dosyasının sürümü ({loaded.Version}) tanınmıyor; "
                    + "varsayılanlar kullanıldı.";

                return AppSettings.Default;
            }

            return loaded.Normalized();
        }
        catch (JsonException exception)
        {
            LastError = "Ayar dosyası okunamadı (bozuk JSON): " + exception.Message
                + " · varsayılanlar kullanıldı.";

            return AppSettings.Default;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LastError = "Ayar dosyası okunamadı: " + exception.Message
                + " · varsayılanlar kullanıldı.";

            return AppSettings.Default;
        }
    }

    /// <summary>
    /// Ayarları kaydeder. Yazma başarısız olursa <c>false</c> döner ve sebep
    /// <see cref="LastError" />'a yazılır; istisna fırlamaz.
    /// </summary>
    /// <param name="settings">Kaydedilecek ayarlar; aralık dışı değerler düzeltilir.</param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<bool> SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        LastError = null;

        try
        {
            var directory = System.IO.Path.GetDirectoryName(_path);

            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(settings.Normalized(), SerializerOptions);

            await File.WriteAllTextAsync(_path, json, new UTF8Encoding(false), ct)
                .ConfigureAwait(false);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LastError = "Ayarlar kaydedilemedi: " + exception.Message;

            return false;
        }
    }
}

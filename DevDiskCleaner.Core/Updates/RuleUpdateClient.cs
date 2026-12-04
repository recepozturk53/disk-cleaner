using System.Text;
using System.Text.Json;
using DevDiskCleaner.Core.Rules;

namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Kural güncelleme kanalını yoklar: indir → imzayı doğrula → önbelleğe yaz
/// (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// Uygulama güncellemesi gerekmez: yeni kurallar bir sonraki açılışta
/// <see cref="SignedRuleProvider" /> aracılığıyla <see cref="RuleLoader" /> zincirine
/// girer. İmza doğrulanmış olması belgeyi ayrıcalıklı yapmaz; risk düşürme engeli ve
/// zorunlu güvenlik metinleri aynen uygulanır.
/// </para>
/// <para>
/// ★ <b>Önbellek yalnızca her kapı geçildiğinde değişir.</b> İmza geçersizse, belge
/// eskiyse, JSON ayrıştırılamıyorsa veya ağ koptuysa diskteki dosyaya dokunulmaz:
/// başarısız bir güncelleme, çalışan bir kurulumu bozmamalı.
/// </para>
/// <para>
/// Yazma atomiktir (geçici dosya + <see cref="File.Move(string, string, bool)" />):
/// yazma ortasında kesilen bir güncelleme yarım bir kural dosyası bırakmamalı.
/// </para>
/// </remarks>
public sealed class RuleUpdateClient
{
    private readonly IRuleChannelSource _source;
    private readonly IRuleSignatureVerifier _verifier;
    private readonly string _cachePath;

    /// <param name="source">Zarfı getiren kaynak.</param>
    /// <param name="verifier">İmza doğrulayıcı.</param>
    /// <param name="cachePath">Doğrulanan zarfın yazılacağı dosya.</param>
    public RuleUpdateClient(
        IRuleChannelSource source,
        IRuleSignatureVerifier verifier,
        string cachePath)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);

        _source = source;
        _verifier = verifier;
        _cachePath = cachePath;
    }

    /// <summary>
    /// Kanalı yoklar ve gerekiyorsa önbelleği günceller. İstisna fırlatmaz: her
    /// sonuç bir <see cref="RuleUpdateResult" />.
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<RuleUpdateResult> CheckAsync(CancellationToken ct = default)
    {
        string raw;

        try
        {
            raw = await _source.FetchAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.Cancelled,
                "Kural güncelleme kontrolü iptal edildi.");
        }
        catch (RuleChannelUnreachableException exception)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.Unreachable,
                $"Kural kanalına ulaşılamadı ({exception.Reason}). "
                + "Mevcut kurallar olduğu gibi kullanılıyor.");
        }

        SignedRuleEnvelope? envelope;

        try
        {
            envelope = RuleChannelJson.Deserialize(raw);
        }
        catch (JsonException)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.SignatureRejected,
                "Kanaldan gelen zarf geçersiz JSON; güncelleme uygulanmadı.");
        }

        if (envelope is null)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.SignatureRejected,
                "Kanaldan gelen zarf boş; güncelleme uygulanmadı.");
        }

        var verdict = _verifier.Verify(envelope);

        if (verdict != SignatureVerdict.Valid)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.SignatureRejected,
                Describe(verdict),
                envelope.PublishedAt);
        }

        if (envelope.PublishedAt is not { } publishedAt)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.SignatureRejected,
                "Kanal zarfında yayın zamanı (publishedAt) yok; "
                + "geri alma denemesi ayırt edilemediği için güncelleme uygulanmadı.");
        }

        // ★ İçerik imzalı olsa bile ayrıştırılabilir olmalı: bozuk bir payload'ı
        // önbelleğe yazmak, bir sonraki açılışta kanalı kullanılamaz hale getirir.
        try
        {
            var document = JsonSerializer.Deserialize<RuleDocument>(
                envelope.Payload!,
                RuleJson.Options);

            if (document is null)
            {
                return new RuleUpdateResult(
                    RuleUpdateStatus.SignatureRejected,
                    "Kanal belgesi boş; güncelleme uygulanmadı.",
                    publishedAt);
            }

            if (document.SchemaVersion != RuleLoader.SupportedSchemaVersion)
            {
                return new RuleUpdateResult(
                    RuleUpdateStatus.SignatureRejected,
                    $"Kanal belgesinin şema sürümü ({document.SchemaVersion}) "
                    + $"desteklenmiyor (beklenen {RuleLoader.SupportedSchemaVersion}); "
                    + "güncelleme uygulanmadı.",
                    publishedAt);
            }
        }
        catch (JsonException)
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.SignatureRejected,
                "Kanal belgesi ayrıştırılamadı; güncelleme uygulanmadı.",
                publishedAt);
        }

        var cached = await ReadCachedPublishedAtAsync(ct).ConfigureAwait(false);

        if (cached is { } previous && publishedAt <= previous)
        {
            return publishedAt == previous
                ? new RuleUpdateResult(
                    RuleUpdateStatus.NoUpdate,
                    "Kural kanalında yeni sürüm yok.",
                    publishedAt)
                : new RuleUpdateResult(
                    RuleUpdateStatus.Rollback,
                    $"Kanaldan gelen belge ({publishedAt:u}) önbellekteki belgeden "
                    + $"({previous:u}) eski; geri alma denemesi olabileceği için "
                    + "reddedildi.",
                    publishedAt);
        }

        if (!await TryWriteCacheAsync(raw, ct).ConfigureAwait(false))
        {
            return new RuleUpdateResult(
                RuleUpdateStatus.CacheWriteFailed,
                "Doğrulanan kural güncellemesi diske yazılamadı; "
                + "mevcut kurallar olduğu gibi kullanılıyor.",
                publishedAt);
        }

        return new RuleUpdateResult(
            RuleUpdateStatus.Updated,
            $"Kural güncellemesi doğrulandı ve uygulandı (yayın: {publishedAt:u}). "
            + "Yeni kurallar bir sonraki taramada geçerli olur.",
            publishedAt);
    }

    private async Task<DateTimeOffset?> ReadCachedPublishedAtAsync(CancellationToken ct)
    {
        if (!File.Exists(_cachePath))
        {
            return null;
        }

        try
        {
            var raw = await File.ReadAllTextAsync(_cachePath, ct).ConfigureAwait(false);
            var cached = RuleChannelJson.Deserialize(raw);

            // Önbellek bozuksa geri alma koruması uygulanamaz; doğrulanmış yeni
            // belgeyi yazmak, bozuk dosyayı tutmaktan iyidir.
            return cached?.PublishedAt;
        }
        catch (Exception exception) when (exception is JsonException
            or IOException
            or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<bool> TryWriteCacheAsync(string raw, CancellationToken ct)
    {
        var temporary = _cachePath + ".tmp";

        try
        {
            var directory = Path.GetDirectoryName(_cachePath);

            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await File.WriteAllTextAsync(temporary, raw, new UTF8Encoding(false), ct)
                .ConfigureAwait(false);

            File.Move(temporary, _cachePath, overwrite: true);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);

            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Geçici dosya kalabilir; güncelleme sonucunu etkilemez.
        }
    }

    private static string Describe(SignatureVerdict verdict) => verdict switch
    {
        SignatureVerdict.Malformed =>
            "Kanal zarfı eksik veya bozuk; güncelleme uygulanmadı.",
        SignatureVerdict.Invalid =>
            "Kanal imzası geçersiz — belge yolda değiştirilmiş olabilir; "
            + "güncelleme uygulanmadı.",
        SignatureVerdict.UnknownKey =>
            "Kanal imzası tanınmayan bir anahtarla atılmış; güncelleme uygulanmadı.",
        _ => "Kanal imzası doğrulanamadı; güncelleme uygulanmadı."
    };
}

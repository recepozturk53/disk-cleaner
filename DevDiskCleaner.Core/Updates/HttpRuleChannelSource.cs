using System.Net.Http;

namespace DevDiskCleaner.Core.Updates;

/// <summary>
/// Kural zarfını HTTPS üzerinden indirir (plan §11, Faz 6).
/// </summary>
/// <remarks>
/// <para>
/// ★ Yalnızca <c>https</c> kabul edilir. İmza zaten içeriği koruyor, ama düz HTTP
/// kanalın adresini ve sürümünü de ağdaki herkese açar ve yanlış bir güven hissi
/// verir.
/// </para>
/// <para>
/// İndirme boyutu sınırlıdır: kanal bir kural dosyası taşır, gigabaytlık bir yanıt
/// yalnızca belleği tüketmeye yarar.
/// </para>
/// <para>
/// İstekte kullanıcıya ait hiçbir bilgi gönderilmez — makine adı, kullanıcı adı,
/// kurulu araçlar, taranan yollar yok. Kanal "hangi kurallar var" sorusunu sorar,
/// "bu makinede ne var" sorusunu sormaz.
/// </para>
/// </remarks>
public sealed class HttpRuleChannelSource : IRuleChannelSource
{
    /// <summary>İndirilebilecek en büyük zarf boyutu (bayt).</summary>
    public const int MaximumResponseBytes = 2 * 1024 * 1024;

    private readonly HttpClient _client;
    private readonly Uri _uri;

    /// <param name="client">Kullanılacak istemci; sahibi çağırandır.</param>
    /// <param name="channelUrl">Kanal adresi; <c>https</c> olmalı.</param>
    /// <exception cref="ArgumentException">Adres geçersiz veya <c>https</c> değil.</exception>
    public HttpRuleChannelSource(HttpClient client, string channelUrl)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelUrl);

        if (!Uri.TryCreate(channelUrl, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException($"Kanal adresi geçersiz: '{channelUrl}'", nameof(channelUrl));
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"Kanal adresi https olmalı: '{channelUrl}'",
                nameof(channelUrl));
        }

        _client = client;
        _uri = uri;
    }

    /// <inheritdoc />
    public string Location => _uri.ToString();

    /// <inheritdoc />
    public async Task<string> FetchAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _client
                .GetAsync(_uri, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new RuleChannelUnreachableException(
                    Location,
                    $"sunucu {(int)response.StatusCode} döndü");
            }

            if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
            {
                throw new RuleChannelUnreachableException(
                    Location,
                    $"yanıt izin verilen boyuttan büyük ({MaximumResponseBytes} bayt)");
            }

            await using var stream = await response.Content
                .ReadAsStreamAsync(ct)
                .ConfigureAwait(false);

            // Content-Length yalan söyleyebilir; akış da sınırlanır.
            var buffer = new byte[MaximumResponseBytes + 1];
            var total = 0;

            while (total < buffer.Length)
            {
                var read = await stream
                    .ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct)
                    .ConfigureAwait(false);

                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total > MaximumResponseBytes)
            {
                throw new RuleChannelUnreachableException(
                    Location,
                    $"yanıt izin verilen boyuttan büyük ({MaximumResponseBytes} bayt)");
            }

            return System.Text.Encoding.UTF8.GetString(buffer, 0, total);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException
            or OperationCanceledException
            or IOException)
        {
            // Zaman aşımı .NET'te TaskCanceledException olarak gelir; iptal belirteci
            // tetiklenmemişse bu bir ağ sorunudur, kullanıcı iptali değil.
            throw new RuleChannelUnreachableException(Location, "ağ hatası", exception);
        }
    }
}

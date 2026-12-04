using System.Text.Json;

namespace DevDiskCleaner.Core.Updates;

/// <summary>Kanal zarfının ayrıştırma ayarları; imzalayan ve doğrulayan aynısını kullanır.</summary>
/// <remarks>
/// ★ Zarf için yorum ve sondaki virgüle <b>izin verilmez</b>: zarf elle düzenlenen
/// bir dosya değil, imzalı bir aktarım biçimi. Gevşek ayrıştırma, imzalanan metin ile
/// okunan metin arasında fark doğmasına zemin hazırlar. Zarfın <c>payload</c>'ı ise
/// normal kural dosyası olduğu için <see cref="DevDiskCleaner.Core.Rules.RuleJson" />
/// ayarlarıyla okunur.
/// </remarks>
internal static class RuleChannelJson
{
    internal static JsonSerializerOptions EnvelopeOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>
    /// Zarfı ayrıştırır; baştaki UTF-8 BOM'u yok sayar.
    /// </summary>
    /// <remarks>
    /// ★ BOM toleransı zorunlu: Windows PowerShell'in <c>Set-Content -Encoding utf8</c>
    /// seçeneği BOM yazar, pek çok editör de yazar. <see cref="JsonSerializer" /> metni
    /// ayrıştırırken BOM'u kabul etmediği için, tolerans olmadan doğru imzalı bir zarf
    /// "geçersiz JSON" diye reddedilir — yani güncelleme hiçbir kurulumda uygulanmaz
    /// ve sebebi imzayla ilgisiz olduğu hâlde imza hatası gibi görünür.
    /// </remarks>
    /// <param name="raw">Ham zarf metni.</param>
    /// <exception cref="JsonException">Metin geçerli JSON değil.</exception>
    internal static SignedRuleEnvelope? Deserialize(string raw)
        => JsonSerializer.Deserialize<SignedRuleEnvelope>(
            raw.AsSpan().TrimStart('﻿').ToString(),
            EnvelopeOptions);
}

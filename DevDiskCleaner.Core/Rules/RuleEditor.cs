using System.Text;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Safety;

namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Kullanıcı kural dosyasını doğrular ve kaydeder (plan §11, Faz 5).
/// </summary>
/// <remarks>
/// <para>
/// ★ Doğrulama gerçek <see cref="RuleLoader" />'ı çalıştırır: risk düşürme engeli,
/// zorunlu güvenlik metinleri ve şema sürümü kontrolü aynı koddan geçer. Düzenleyici
/// için ikinci bir doğrulayıcı yazmak, zamanla ikisinin ayrışması demekti.
/// </para>
/// <para>
/// ★ Doğrulama bir adım daha gider ve <see cref="PathGuard" />'ı da sorar: kullanıcının
/// yazdığı yol silinemeyecekse kaydetmeden önce söylenir. Kaydedip çalıştırma anında
/// "güvenlik kontrolü reddetti" demek kötü bir deneyim; hata düzenleyicide görünmeli.
/// </para>
/// <para>
/// Kaydetme <b>atomik</b>: geçici dosyaya yazılır, sonra taşınır. Yazma yarıda
/// kesilirse kullanıcı hem eski hem yeni kuralını kaybetmez.
/// </para>
/// </remarks>
public sealed class RuleEditor
{
    private readonly string _path;

    /// <param name="path">Kullanıcı kural dosyasının yolu.</param>
    public RuleEditor(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        _path = path;
    }

    /// <summary>Varsayılan konumu kullanan düzenleyici.</summary>
    public static RuleEditor CreateDefault() => new(FileRuleProvider.DefaultUserRulesPath);

    /// <summary>Düzenlenen dosyanın yolu.</summary>
    public string FilePath => _path;

    /// <summary>
    /// Dosyanın şu anki içeriğini okur; dosya yoksa düzenlemeye başlanabilecek bir
    /// iskelet döndürür.
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<string> ReadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_path))
        {
            return Template;
        }

        try
        {
            return await File.ReadAllTextAsync(_path, ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Template;
        }
    }

    /// <summary>
    /// Metni doğrular; <b>hiçbir şey kaydetmez</b>.
    /// </summary>
    /// <param name="json">Kullanıcının yazdığı kural JSON'u.</param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<RuleValidation> ValidateAsync(string json, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(json);

        RuleSet ruleSet;

        try
        {
            // Gömülü kurallar da yüklenir: kullanıcı metni onların üzerine binecek,
            // bu yüzden risk düşürme engeli ancak ikisi birlikte denetlenirse işler.
            ruleSet = await new RuleLoader([new BuiltInRules(), new TextRuleProvider(json)])
                .LoadAsync(ct)
                .ConfigureAwait(false);
        }
        catch (RuleFormatException exception)
        {
            return RuleValidation.Invalid([exception.Message]);
        }

        var errors = new List<string>();
        var warnings = new List<string>();

        foreach (var issue in ruleSet.Issues)
        {
            var text = issue.TargetId is null
                ? $"{issue.Source}: {issue.Reason}"
                : $"{issue.Source} · {issue.TargetId}: {issue.Reason}";

            // Gömülü kuralların sorunları kullanıcının hatası değil; onları uyarı
            // olarak göster, kaydetmeyi engelleme.
            if (string.Equals(issue.Source, "düzenleyici", StringComparison.Ordinal))
            {
                errors.Add(text);
            }
            else
            {
                warnings.Add(text);
            }
        }

        // Yolların silinebilirliği: kapsam kuralların kendisinden türetildiği için
        // "kapsam dışı" burada çıkmaz; çıkan her ret gerçek bir güvenlik reddidir
        // (sürücü kökü, korunan klasör, çok kısa yol, 8.3 kısa ad).
        var guard = new PathGuard(PlanBuilder.CreateScope(ruleSet.Targets));

        foreach (var target in ruleSet.Targets)
        {
            foreach (var path in target.Method.AffectedPaths)
            {
                if (guard.IsDeletable(path, out var reason))
                {
                    continue;
                }

                // Reparse point bu makineye özgü bir durum, kural hatası değil.
                if (reason == "reparse point (junction/symlink)")
                {
                    warnings.Add($"{target.Id} → {path}: {reason} (bu makinede atlanacak)");
                    continue;
                }

                warnings.Add($"{target.Id} → {path}: güvenlik kontrolü reddediyor — {reason}");
            }
        }

        return errors.Count > 0
            ? RuleValidation.Invalid(errors, warnings)
            : RuleValidation.Valid(ruleSet.Targets.Count, warnings);
    }

    /// <summary>
    /// Metni doğrular ve geçerliyse kaydeder. Geçersizse <b>dosyaya dokunmaz</b>.
    /// </summary>
    /// <param name="json">Kaydedilecek kural JSON'u.</param>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<RuleValidation> SaveAsync(string json, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(json, ct).ConfigureAwait(false);

        if (!validation.IsValid)
        {
            return validation;
        }

        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_path));

            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Atomik yazma: yarıda kesilen yazma eski dosyayı bozmaz.
            var temporary = _path + ".tmp";

            await File.WriteAllTextAsync(temporary, json, new UTF8Encoding(false), ct)
                .ConfigureAwait(false);

            File.Move(temporary, _path, overwrite: true);

            return validation;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return RuleValidation.Invalid([$"Kural dosyası kaydedilemedi: {exception.Message}"]);
        }
    }

    /// <summary>
    /// Boş bir kural dosyası iskeleti. Yorum alanı JSON'da olmadığı için açıklama
    /// <c>"_note"</c> alanında taşınır.
    /// </summary>
    public const string Template = """
        {
          "schemaVersion": 1,
          "targets": [
            {
              "id": "ornek.onbellek",
              "displayName": "Örnek önbellek",
              "category": "Paket Önbelleği",
              "risk": "Safe",
              "enabledByDefault": false,
              "path": "%LOCALAPPDATA%\\OrnekArac\\cache",
              "method": { "type": "ClearDirectoryContents" },
              "safetyRationale": "Buraya neden silinmesinin güvenli olduğunu yazın.",
              "consequence": "Buraya silindiğinde ne kaybedileceğini yazın."
            }
          ]
        }
        """;
}

/// <summary>Kural metninin doğrulama sonucu.</summary>
/// <param name="IsValid">Kaydedilebilir mi.</param>
/// <param name="TargetCount">Geçerliyse yüklenen hedef sayısı.</param>
/// <param name="Errors">Kaydetmeyi engelleyen hatalar.</param>
/// <param name="Warnings">
/// Engellemeyen ama kullanıcının bilmesi gereken durumlar (reddedilen yol, atlanan
/// hedef, risk düşürme denemesi).
/// </param>
public sealed record RuleValidation(
    bool IsValid,
    int TargetCount,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Geçerli sonuç.</summary>
    /// <param name="targetCount">Yüklenen hedef sayısı.</param>
    /// <param name="warnings">Uyarılar.</param>
    public static RuleValidation Valid(int targetCount, IReadOnlyList<string>? warnings = null)
        => new(true, targetCount, [], warnings ?? []);

    /// <summary>Geçersiz sonuç.</summary>
    /// <param name="errors">Hatalar.</param>
    /// <param name="warnings">Uyarılar.</param>
    public static RuleValidation Invalid(
        IReadOnlyList<string> errors,
        IReadOnlyList<string>? warnings = null)
        => new(false, 0, errors, warnings ?? []);
}

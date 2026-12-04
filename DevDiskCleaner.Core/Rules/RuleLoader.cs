namespace DevDiskCleaner.Core.Rules;

/// <summary>
/// Kural kaynaklarını sırayla okur, doğrular ve birleştirir (plan §6).
/// </summary>
/// <remarks>
/// <para>
/// Birleştirme sırası: gömülü kurallar → <c>%APPDATA%\DevDiskCleaner\rules.json</c>
/// → <c>--rules &lt;path&gt;</c>. Sonraki kaynak aynı kimliği kullanırsa hedefi
/// değiştirir veya <c>"enabled": false</c> ile devre dışı bırakır.
/// </para>
/// <para>
/// ★ Kullanıcı kuralı risk seviyesini <b>düşüremez</b>: <see cref="RiskLevel.Sensitive"/>
/// bir hedefi <see cref="RiskLevel.Safe"/> yapmak, Docker volume'ü gibi veri içeren
/// bir hedefi "tümünü seç" kapsamına sokardı. Düşürme denemesi yok sayılır ve
/// <see cref="RuleLoadIssue"/> olarak bildirilir.
/// </para>
/// <para>
/// Geçersiz hedef taramayı durdurmaz; atlanır ve sebebi bildirilir. "Hedef yok" ile
/// "hedef okunamadı" karıştırılmaz.
/// </para>
/// </remarks>
public sealed class RuleLoader
{
    /// <summary>Desteklenen şema sürümü. Farklı sürümdeki dosya reddedilir.</summary>
    public const int SupportedSchemaVersion = 1;

    private readonly IReadOnlyList<IRuleProvider> _providers;

    /// <param name="providers">
    /// Kaynaklar, birleştirme sırasıyla. İlk kaynak gömülü kurallar olmalıdır.
    /// </param>
    public RuleLoader(IEnumerable<IRuleProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        _providers = [.. providers];
    }

    /// <summary>
    /// Varsayılan kaynak zinciri: gömülü kurallar → imzalı güncelleme kanalı →
    /// kullanıcı dosyası (+ verilen dosya).
    /// </summary>
    /// <remarks>
    /// ★ İmzalı kanal (Faz 6) kullanıcı dosyasından <b>önce</b> okunur: kullanıcının
    /// kendi düzenlemeleri uzaktan gelen güncellemenin üstünde kalmalı. Ters sırada,
    /// kullanıcının kapattığı bir hedef bir güncellemeyle sessizce geri açılabilirdi.
    /// Kanal dosyasının imzası doğrulanamazsa belge kullanılmaz ve zincir gömülü
    /// kurallarla devam eder.
    /// </remarks>
    /// <param name="extraRulesPath"><c>--rules</c> ile verilen dosya; yoksa <c>null</c>.</param>
    public static RuleLoader CreateDefault(string? extraRulesPath = null)
    {
        var providers = new List<IRuleProvider>
        {
            new BuiltInRules(),
            Updates.SignedRuleProvider.CreateDefault(),
            new FileRuleProvider(FileRuleProvider.DefaultUserRulesPath)
        };

        if (!string.IsNullOrWhiteSpace(extraRulesPath))
        {
            providers.Add(new FileRuleProvider(extraRulesPath));
        }

        return new RuleLoader(providers);
    }

    /// <summary>
    /// Tüm kaynakları okur ve birleşik kuralları döndürür. Bir kaynağın bozuk olması
    /// diğerlerini iptal etmez.
    /// </summary>
    /// <param name="ct">İptal belirteci.</param>
    public async Task<RuleSet> LoadAsync(CancellationToken ct = default)
    {
        // Sıra korunmalı: UI ağacı ve birleştirme kimlik sırasına göre çalışır.
        var merged = new Dictionary<string, CleanupTarget>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var issues = new List<RuleLoadIssue>();

        foreach (var provider in _providers)
        {
            ct.ThrowIfCancellationRequested();

            RuleDocument? document;

            try
            {
                document = await provider.ReadAsync(ct).ConfigureAwait(false);
            }
            catch (RuleFormatException exception)
            {
                issues.Add(new RuleLoadIssue(provider.Source, null, exception.Reason));
                continue;
            }

            if (document is null)
            {
                continue;
            }

            if (document.SchemaVersion != SupportedSchemaVersion)
            {
                issues.Add(new RuleLoadIssue(
                    provider.Source,
                    null,
                    $"desteklenmeyen şema sürümü {document.SchemaVersion} "
                    + $"(beklenen {SupportedSchemaVersion})"));
                continue;
            }

            foreach (var definition in document.Targets)
            {
                ct.ThrowIfCancellationRequested();
                Apply(provider.Source, definition, merged, order, issues);
            }
        }

        var targets = order
            .Where(merged.ContainsKey)
            .Select(id => merged[id])
            .OrderBy(target => target.Category, StringComparer.CurrentCulture)
            .ThenBy(target => target.DisplayName, StringComparer.CurrentCulture)
            .ToArray();

        return new RuleSet(targets, issues);
    }

    private static void Apply(
        string source,
        RuleTargetDefinition definition,
        Dictionary<string, CleanupTarget> merged,
        List<string> order,
        List<RuleLoadIssue> issues)
    {
        var id = definition.Id?.Trim();

        if (string.IsNullOrWhiteSpace(id))
        {
            issues.Add(new RuleLoadIssue(source, null, "hedefin kimliği (id) yok"));
            return;
        }

        if (definition.Enabled == false)
        {
            // Devre dışı bırakma: gömülü bir hedefi kullanıcı kuralı kaldırabilir.
            merged.Remove(id);
            return;
        }

        var existing = merged.GetValueOrDefault(id);

        if (!TryBuild(source, id, definition, existing, issues, out var target))
        {
            // Geçersiz güncelleme önceki geçerli hâli bozmamalı.
            return;
        }

        if (existing is null)
        {
            order.Add(id);
        }

        merged[id] = target;
    }

    private static bool TryBuild(
        string source,
        string id,
        RuleTargetDefinition definition,
        CleanupTarget? existing,
        List<RuleLoadIssue> issues,
        out CleanupTarget target)
    {
        target = default!;

        var displayName = Pick(definition.DisplayName, existing?.DisplayName);
        var category = Pick(definition.Category, existing?.Category);
        var safetyRationale = Pick(definition.SafetyRationale, existing?.SafetyRationale);
        var consequence = Pick(definition.Consequence, existing?.Consequence);

        if (displayName is null || category is null)
        {
            issues.Add(new RuleLoadIssue(source, id, "displayName veya category eksik"));
            return false;
        }

        // Plan §7 / kabul kriteri 8: her hedefte bu iki metin zorunlu. Boşsa hedef
        // UI'da "neden güvenli" sorusunu cevaplayamaz, bu yüzden hiç listelenmez.
        if (safetyRationale is null || consequence is null)
        {
            issues.Add(new RuleLoadIssue(
                source,
                id,
                "safetyRationale veya consequence eksik — bu metinler zorunludur"));
            return false;
        }

        if (!TryResolveRisk(source, id, definition.Risk, existing?.Risk, issues, out var risk))
        {
            return false;
        }

        if (!TryBuildMethod(definition, existing?.Method, out var method, out var methodError))
        {
            issues.Add(new RuleLoadIssue(source, id, methodError));
            return false;
        }

        target = new CleanupTarget
        {
            Id = id,
            DisplayName = displayName,
            Category = category,
            Risk = risk,
            SafetyRationale = safetyRationale,
            Consequence = consequence,
            Method = method,
            Detector = Pick(definition.Detector, existing?.Detector),
            RequiresExplicitConsent = definition.RequiresExplicitConsent
                ?? existing?.RequiresExplicitConsent ?? false,
            EnabledByDefault = definition.EnabledByDefault ?? existing?.EnabledByDefault ?? true,
            ItemizedConsent = definition.ItemizedConsent ?? existing?.ItemizedConsent ?? false,
            RequiresElevation = definition.RequiresElevation ?? existing?.RequiresElevation ?? false,
            BlockingProcesses = definition.BlockingProcesses is { Count: > 0 } processes
                ? [.. processes.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim())]
                : existing?.BlockingProcesses ?? []
        };

        return true;
    }

    private static bool TryResolveRisk(
        string source,
        string id,
        string? raw,
        RiskLevel? existing,
        List<RuleLoadIssue> issues,
        out RiskLevel risk)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (existing is { } inherited)
            {
                risk = inherited;
                return true;
            }

            issues.Add(new RuleLoadIssue(source, id, "risk seviyesi yok"));
            risk = default;
            return false;
        }

        if (!Enum.TryParse(raw.Trim(), ignoreCase: true, out risk)
            || !Enum.IsDefined(risk))
        {
            issues.Add(new RuleLoadIssue(source, id, $"tanınmayan risk seviyesi '{raw}'"));
            return false;
        }

        if (existing is { } previous && risk < previous)
        {
            // ★ Risk düşürme engeli. Hedef korunur, ama eski (yüksek) seviyesiyle.
            issues.Add(new RuleLoadIssue(
                source,
                id,
                $"risk seviyesi düşürülemez ({previous} → {risk}); {previous} olarak bırakıldı"));
            risk = previous;
        }

        return true;
    }

    private static bool TryBuildMethod(
        RuleTargetDefinition definition,
        CleanupMethod? existing,
        out CleanupMethod method,
        out string error)
    {
        method = default!;
        error = string.Empty;

        if (definition.Method is null)
        {
            if (existing is not null)
            {
                method = existing;
                return true;
            }

            error = "method tanımı yok";
            return false;
        }

        return TryBuildMethod(definition.Method, definition, out method, out error);
    }

    private static bool TryBuildMethod(
        RuleMethodDefinition definition,
        RuleTargetDefinition owner,
        out CleanupMethod method,
        out string error)
    {
        method = default!;
        error = string.Empty;

        var type = definition.Type?.Trim();

        if (string.IsNullOrWhiteSpace(type))
        {
            error = "method.type yok";
            return false;
        }

        // Yöntem kendi yolunu vermezse hedefin path alanı kullanılır: kural dosyasında
        // yolu iki kez yazmak zorunda kalmamak için.
        var rawPath = definition.Path ?? owner.Path;

        switch (type.ToLowerInvariant())
        {
            case "cleardirectorycontents":
                if (!PathExpander.TryExpand(rawPath, out var clearPath))
                {
                    error = $"yol çözümlenemedi: '{rawPath}'";
                    return false;
                }

                method = new CleanupMethod.ClearDirectoryContents(clearPath!);
                return true;

            case "deletedirectory":
                if (!PathExpander.TryExpand(rawPath, out var deletePath))
                {
                    error = $"yol çözümlenemedi: '{rawPath}'";
                    return false;
                }

                method = new CleanupMethod.DeleteDirectory(deletePath!);
                return true;

            case "deletefiles":
                var rawPaths = definition.Paths ?? owner.Paths;

                if (rawPaths is null || rawPaths.Count == 0)
                {
                    error = "DeleteFiles için paths listesi yok";
                    return false;
                }

                var files = new List<string>();

                foreach (var candidate in rawPaths)
                {
                    if (!PathExpander.TryExpand(candidate, out var file))
                    {
                        error = $"yol çözümlenemedi: '{candidate}'";
                        return false;
                    }

                    files.Add(file!);
                }

                method = new CleanupMethod.DeleteFiles(files);
                return true;

            case "toolcommand":
                if (string.IsNullOrWhiteSpace(definition.Exe))
                {
                    error = "ToolCommand için exe yok";
                    return false;
                }

                // Komutun kazancı ölçülemeyebilir (yol yoksa); bu hata değil.
                PathExpander.TryExpand(rawPath, out var measured);

                CleanupMethod? fallback = null;

                if (owner.Fallback is not null
                    && TryBuildMethod(owner.Fallback, owner, out var built, out _))
                {
                    fallback = built;
                }

                method = new CleanupMethod.ToolCommand(
                    definition.Exe.Trim(),
                    definition.Args?.Trim() ?? string.Empty,
                    measured,
                    fallback);
                return true;

            case "itempaths":
                if (!PathExpander.TryExpand(rawPath, out var itemRoot))
                {
                    error = $"yol çözümlenemedi: '{rawPath}'";
                    return false;
                }

                method = new CleanupMethod.ItemPaths(itemRoot!);
                return true;

            case "itemcommand":
                if (string.IsNullOrWhiteSpace(definition.Exe))
                {
                    error = "ItemCommand için exe yok";
                    return false;
                }

                var itemArguments = definition.Args?.Trim() ?? string.Empty;

                if (!itemArguments.Contains(CleanupMethod.ItemCommand.ItemPlaceholder, StringComparison.Ordinal))
                {
                    // Yer tutucu yoksa komut her öğe için aynı çalışır; bu, tek tek
                    // onayın anlamını yok eder ve toplu silmeye dönüşebilir.
                    error = $"ItemCommand argümanları {CleanupMethod.ItemCommand.ItemPlaceholder} "
                        + "yer tutucusunu içermeli";
                    return false;
                }

                method = new CleanupMethod.ItemCommand(definition.Exe.Trim(), itemArguments);
                return true;

            case "keepversions":
                if (!PathExpander.TryExpand(rawPath, out var rootPath))
                {
                    error = $"yol çözümlenemedi: '{rawPath}'";
                    return false;
                }

                method = new CleanupMethod.KeepVersions(rootPath!);
                return true;

            default:
                error = $"tanınmayan method.type '{type}'";
                return false;
        }
    }

    private static string? Pick(string? candidate, string? fallback)
        => string.IsNullOrWhiteSpace(candidate) ? fallback : candidate.Trim();
}

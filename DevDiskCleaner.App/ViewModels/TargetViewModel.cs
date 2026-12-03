using System.Collections.Generic;
using System.Linq;
using DevDiskCleaner.App.Services;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// Sonuç ağacındaki tek hedef (plan §7 adım 3). Faz 2'de <b>salt okunur</b>:
/// seçim kutusu ve silme yok.
/// </summary>
public sealed class TargetViewModel
{
    private readonly ScannedTarget _scanned;

    /// <param name="scanned">Taranmış hedef.</param>
    public TargetViewModel(ScannedTarget scanned)
    {
        ArgumentNullException.ThrowIfNull(scanned);
        _scanned = scanned;
    }

    /// <summary>Hedefin adı.</summary>
    public string DisplayName => _scanned.Target.DisplayName;

    /// <summary>Hedefin yolları, tek satırda.</summary>
    public string Paths => string.Join(", ", _scanned.Target.Method.AffectedPaths);

    /// <summary>
    /// Gösterilen boyut. Ölçüm güvenilmezse boyut yerine durum yazılır: "0 GB" ile
    /// "ölçemedim" karıştırılmaz (plan §4).
    /// </summary>
    public string SizeText => _scanned.Status switch
    {
        ScanStatus.Ok => ByteFormatter.Format(_scanned.AllocatedBytes),
        ScanStatus.PartiallyDenied => $"≥ {ByteFormatter.Format(_scanned.AllocatedBytes)}",
        ScanStatus.NotFound => "yok",
        _ => "ölçülemedi"
    };

    /// <summary>Risk etiketi.</summary>
    public string RiskText => _scanned.Target.Risk switch
    {
        RiskLevel.Safe => "Güvenli",
        RiskLevel.Moderate => "Orta",
        RiskLevel.Sensitive => "HASSAS",
        _ => _scanned.Target.Risk.ToString()
    };

    /// <summary>Risk rengi (plan §7: Safe nötr, Moderate sarı, Sensitive kırmızı).</summary>
    public string RiskColor => _scanned.Target.Risk switch
    {
        RiskLevel.Safe => "#4A6472",
        RiskLevel.Moderate => "#8A6100",
        RiskLevel.Sensitive => "#A51B1B",
        _ => "#4A6472"
    };

    /// <summary>NEDEN güvenli — her hedefte zorunlu, UI'da görünür (kabul kriteri 8).</summary>
    public string SafetyRationale => _scanned.Target.SafetyRationale;

    /// <summary>Silinirse ne olur — her hedefte zorunlu, UI'da görünür.</summary>
    public string Consequence => _scanned.Target.Consequence;

    /// <summary>Dosya sayısı.</summary>
    public string FileCountText => $"{_scanned.FileCount} dosya";

    /// <summary>
    /// Ölçümle ilgili uyarılar: kısmi erişim, sparse farkı, atlanan junction,
    /// yönetici gereksinimi. Boşsa UI uyarı satırı göstermez.
    /// </summary>
    public string Notes
    {
        get
        {
            var notes = new List<string>();

            if (_scanned.Status == ScanStatus.PartiallyDenied)
            {
                notes.Add($"{_scanned.DeniedPathCount} yola erişilemedi — gerçek boyut daha büyük");
            }

            if (_scanned.Status is ScanStatus.TimedOut)
            {
                notes.Add("zaman aşımı — boyut kısmi");
            }

            if (_scanned.Status is ScanStatus.Locked)
            {
                notes.Add("hedef kilitli — ölçülemedi");
            }

            if (_scanned.HasSparseDiscrepancy)
            {
                notes.Add(
                    $"mantıksal {ByteFormatter.Format(_scanned.LogicalBytes)} — "
                    + "sparse/sıkıştırılmış dosya, kazanç fiziksel boyut kadardır");
            }

            if (_scanned.SkippedReparsePointCount > 0)
            {
                notes.Add($"{_scanned.SkippedReparsePointCount} junction izlenmedi");
            }

            if (_scanned.Target.RequiresElevation)
            {
                notes.Add("yönetici yetkisi gerekir");
            }

            if (_scanned.Target.NeedsExplicitConsent)
            {
                notes.Add("ayrı açık onay gerekir");
            }

            return string.Join(" · ", notes);
        }
    }

    /// <summary>Uyarı satırı gösterilecek mi?</summary>
    public bool HasNotes => Notes.Length > 0;

    /// <summary>
    /// Bu hedef "tümünü seç" kapsamında işaretli gelir mi? Faz 2'de yalnızca bilgi
    /// amaçlı gösterilir; seçim Faz 3'te etkinleşir.
    /// </summary>
    public bool IsSelectedByDefault => _scanned.IsSelectedByDefault;
}

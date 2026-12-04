using System.Collections.Generic;
using System.Linq;
using DevDiskCleaner.App.Services;
using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// Sonuç ağacındaki tek hedef (plan §7 adım 3). Faz 3'te seçilebilir: kullanıcı
/// işaretler, onay ekranından geçer, sonra yürütülür.
/// </summary>
public sealed class TargetViewModel : ObservableObject
{
    private readonly ScannedTarget _scanned;
    private readonly Action? _selectionChanged;
    private bool _isSelected;
    private string _outcomeText = string.Empty;

    /// <param name="scanned">Taranmış hedef.</param>
    /// <param name="selectionChanged">
    /// Seçim değiştiğinde kategorinin ve toplamların güncellenmesi için çağrılır.
    /// </param>
    public TargetViewModel(ScannedTarget scanned, Action? selectionChanged = null)
    {
        ArgumentNullException.ThrowIfNull(scanned);

        _scanned = scanned;
        _selectionChanged = selectionChanged;

        Items =
        [
            .. scanned.Items.Select(item => new DetectedItemViewModel(item, selectionChanged))
        ];

        // ★ Hassas hedefler asla varsayılan işaretli gelmez (kabul kriteri 7);
        // bu karar modelde hesaplanır, UI yalnızca gösterir.
        _isSelected = scanned.IsSelectedByDefault;
    }

    /// <summary>Taranmış hedef; seçim yürütmeye bu nesneyle girer.</summary>
    public ScannedTarget Scanned => _scanned;

    /// <summary>
    /// Kullanıcı bu hedefi işaretledi mi? Yalnızca <see cref="CanSelect"/> ise
    /// değiştirilebilir: ölçülemeyen hedefin ne kadar sileceği bilinmez.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!CanSelect)
            {
                return;
            }

            if (SetProperty(ref _isSelected, value))
            {
                _selectionChanged?.Invoke();
            }
        }
    }

    /// <summary>
    /// Hedef seçilebilir mi? Bulunmayan hedefte silinecek bir şey yok; ölçülemeyen
    /// hedefte kazanç bilinmiyor, ama kullanıcı yine de deneyebilsin diye izin verilir.
    /// </summary>
    /// <remarks>
    /// ★ Tespiti başarısız hedef işaretlenemez (plan §5): hangi sürümün kullanıldığını
    /// veya Docker'ın ne tuttuğunu bilmeden silmek veri ya da build kaybı demek.
    /// Hedef listede kalır ve <see cref="DetectionNote"/> sebebi söyler.
    /// </remarks>
    public bool CanSelect => _scanned.Status != ScanStatus.NotFound && _scanned.IsActionable;

    /// <summary>
    /// Yürütme sonrası bu hedefe ne olduğu; yürütme öncesi boş. UI "silindi" ile
    /// "atlandı" ve "guard reddetti" arasındaki farkı gösterir.
    /// </summary>
    public string OutcomeText
    {
        get => _outcomeText;
        set
        {
            if (SetProperty(ref _outcomeText, value))
            {
                OnPropertyChanged(nameof(HasOutcome));
            }
        }
    }

    /// <summary>Yürütme sonucu gösterilecek mi?</summary>
    public bool HasOutcome => OutcomeText.Length > 0;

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

            if (_scanned.Status is ScanStatus.DetectionFailed)
            {
                // Sebep DetectionNote'ta yazar (ör. "Docker daemon çalışmıyor").
                notes.Add("tespit doğrulanamadı — bu hedef silinmez");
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

    /// <summary>
    /// Tek tek onaylanacak alt öğeler (plan §5); yoksa boş. Hiçbiri varsayılan
    /// işaretli değildir.
    /// </summary>
    public IReadOnlyList<DetectedItemViewModel> Items { get; }

    /// <summary>Öğe listesi gösterilecek mi?</summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>
    /// Bu hedefte her öğe ayrı onaylanır mı? UI o zaman toplu onay sunmaz.
    /// </summary>
    public bool NeedsItemizedConsent => _scanned.NeedsItemizedConsent;

    /// <summary>Kullanıcının onayladığı öğe kimlikleri.</summary>
    public IReadOnlySet<string> ApprovedItemIds => Items
        .Where(item => item.IsApproved)
        .Select(item => item.Id)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Detector'ın açıklaması: neden ölçülemedi, hangi sürüm neden korunuyor,
    /// Docker kapalı mı (kabul kriteri 5). Yoksa boş.
    /// </summary>
    public string DetectionNote => _scanned.DetectionNote ?? string.Empty;

    /// <summary>Detector açıklaması gösterilecek mi?</summary>
    public bool HasDetectionNote => DetectionNote.Length > 0;

    /// <summary>
    /// Hedef bu makinede gerçekten silinebilir mi? Tespit başarısızsa hayır —
    /// UI hedefi gösterir ama işaretlenmesine izin vermez.
    /// </summary>
    public bool IsActionable => _scanned.IsActionable;
}

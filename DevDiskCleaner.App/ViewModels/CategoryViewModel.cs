using System;
using System.Collections.Generic;
using System.Linq;
using DevDiskCleaner.App.Services;
using DevDiskCleaner.Core.Planning;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>Sonuç ağacındaki kategori düğümü (plan §7 adım 3).</summary>
public sealed class CategoryViewModel : ObservableObject
{
    private readonly Action? _selectionChanged;
    private bool _suppressCascade;

    /// <param name="category">Plandaki kategori.</param>
    /// <param name="selectionChanged">Seçim değiştiğinde toplamları güncelleyen geri çağrım.</param>
    public CategoryViewModel(PlanCategory category, Action? selectionChanged = null)
    {
        ArgumentNullException.ThrowIfNull(category);

        _selectionChanged = selectionChanged;

        Name = category.Name;
        AllocatedBytes = category.AllocatedBytes;
        HasSensitiveTargets = category.HasSensitiveTargets;

        Targets = [.. category.Targets.Select(target => new TargetViewModel(target, OnTargetSelectionChanged))];
    }

    /// <summary>Kategori adı.</summary>
    public string Name { get; }

    /// <summary>Kategorinin toplam fiziksel boyutu.</summary>
    public long AllocatedBytes { get; }

    /// <summary>Gösterilen toplam.</summary>
    public string SizeText => ByteFormatter.Format(AllocatedBytes);

    /// <summary>Kategoride hassas hedef var mı? UI uyarı gösterir.</summary>
    public bool HasSensitiveTargets { get; }

    /// <summary>Kategorinin hedefleri, boyuta göre azalan.</summary>
    public IReadOnlyList<TargetViewModel> Targets { get; }

    /// <summary>Kategoride işaretli hedeflerin toplam boyutu.</summary>
    public long SelectedAllocatedBytes => Targets
        .Where(target => target.IsSelected)
        .Sum(target => target.Scanned.AllocatedBytes);

    /// <summary>Kategori başlığında gösterilen "seçili" özeti.</summary>
    public string SelectionText => SelectedCount == 0
        ? "seçili yok"
        : $"{SelectedCount} seçili · {ByteFormatter.Format(SelectedAllocatedBytes)}";

    /// <summary>İşaretli hedef sayısı.</summary>
    public int SelectedCount => Targets.Count(target => target.IsSelected);

    /// <summary>
    /// Kategori "tümünü seç" kutusu. Üç durumlu: hepsi seçili / hiçbiri / kısmi.
    /// </summary>
    /// <remarks>
    /// ★ "Tümünü seç" hassas hedefleri <b>atlar</b> (plan §7, kabul kriteri 7):
    /// hassas hedef yalnızca tek tek işaretlenebilir.
    /// </remarks>
    public bool? IsAllSelected
    {
        get
        {
            var selectable = Targets.Where(target => target.CanSelect).ToArray();

            if (selectable.Length == 0)
            {
                return false;
            }

            var selected = selectable.Count(target => target.IsSelected);

            return selected switch
            {
                0 => false,
                _ when selected == selectable.Length => true,
                _ => null
            };
        }

        set
        {
            if (value is not { } select)
            {
                return;
            }

            _suppressCascade = true;

            try
            {
                foreach (var target in Targets.Where(target => target.CanSelect))
                {
                    // Hassas hedef "tümünü seç" ile işaretlenmez; kaldırma serbest.
                    if (select && target.Scanned.Target.NeedsExplicitConsent)
                    {
                        continue;
                    }

                    // ★ Tek tek onay isteyen hedef de atlanır (plan §5): kullanıcı
                    // öğeleri okumadan toplu işaretlemek, onayın anlamını yok eder.
                    if (select && target.NeedsItemizedConsent)
                    {
                        continue;
                    }

                    target.IsSelected = select;
                }
            }
            finally
            {
                _suppressCascade = false;
            }

            OnTargetSelectionChanged();
        }
    }

    /// <summary>Hedef seçimleri değiştikten sonra türetilmiş alanları bildirir.</summary>
    public void RefreshSelection()
    {
        OnPropertyChanged(nameof(IsAllSelected));
        OnPropertyChanged(nameof(SelectedAllocatedBytes));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectionText));
    }

    private void OnTargetSelectionChanged()
    {
        if (_suppressCascade)
        {
            return;
        }

        RefreshSelection();
        _selectionChanged?.Invoke();
    }
}

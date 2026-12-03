using System.Collections.Generic;
using System.Linq;
using DevDiskCleaner.App.Services;
using DevDiskCleaner.Core.Planning;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>Sonuç ağacındaki kategori düğümü (plan §7 adım 3).</summary>
public sealed class CategoryViewModel
{
    /// <param name="category">Plandaki kategori.</param>
    public CategoryViewModel(PlanCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);

        Name = category.Name;
        AllocatedBytes = category.AllocatedBytes;
        HasSensitiveTargets = category.HasSensitiveTargets;
        Targets = [.. category.Targets.Select(target => new TargetViewModel(target))];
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
}

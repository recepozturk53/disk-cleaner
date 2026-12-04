using DevDiskCleaner.App.Services;
using DevDiskCleaner.Core.Detectors;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// Tek tek onaylanan bir alt öğe: Docker volume'ü, kullanılmayan system-image,
/// AVD snapshot'ı (plan §5).
/// </summary>
/// <remarks>
/// ★ Bu öğeler <b>asla</b> varsayılan işaretli gelmez. Oturumda "kullanılmıyor"
/// görünen 36 Docker volume'ünden bazıları gerçek veritabanı verisiydi; kullanıcı
/// listeyi tek tek okuyup her birini kendisi işaretlemeli.
/// </remarks>
public sealed class DetectedItemViewModel : ObservableObject
{
    private readonly DetectedItem _item;
    private readonly Action? _selectionChanged;
    private bool _isApproved;

    /// <param name="item">Detector'ın bulduğu öğe.</param>
    /// <param name="selectionChanged">Onay değiştiğinde toplamları güncellemek için.</param>
    public DetectedItemViewModel(DetectedItem item, Action? selectionChanged = null)
    {
        ArgumentNullException.ThrowIfNull(item);

        _item = item;
        _selectionChanged = selectionChanged;
    }

    /// <summary>Yürütmede kullanılacak kimlik.</summary>
    public string Id => _item.Id;

    /// <summary>
    /// Kullanıcı bu öğeyi onayladı mı? Varsayılan <c>false</c> — her zaman.
    /// </summary>
    public bool IsApproved
    {
        get => _isApproved;
        set
        {
            if (SetProperty(ref _isApproved, value))
            {
                _selectionChanged?.Invoke();
            }
        }
    }

    /// <summary>Öğenin adı.</summary>
    public string DisplayName => _item.DisplayName;

    /// <summary>
    /// Boyut; ölçülemediyse "ölçülemedi". ★ "0 B" ile karıştırılmaz.
    /// </summary>
    public string SizeText => _item.AllocatedBytes is { } bytes
        ? ByteFormatter.Format(bytes)
        : "ölçülemedi";

    /// <summary>Son kullanım; bilinmiyorsa boş.</summary>
    public string LastUsedText => _item.LastUsedUtc is { } used
        ? used.ToLocalTime().ToString("dd.MM.yyyy")
        : string.Empty;

    /// <summary>Kullanıcının kararını vermesi için ek bilgi; yoksa boş.</summary>
    public string Detail => _item.Detail ?? string.Empty;

    /// <summary>Ek bilgi satırı gösterilecek mi?</summary>
    public bool HasDetail => Detail.Length > 0;
}

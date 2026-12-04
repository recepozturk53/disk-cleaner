using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using DevDiskCleaner.Core.Reporting;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Settings;
using DevDiskCleaner.Core.Updates;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// Ayarlar ve kural düzenleyici paneli (plan §11, Faz 5).
/// </summary>
/// <remarks>
/// ★ Burada <b>güvenlik kapısı kapatan</b> hiçbir anahtar yoktur: yazılı onay,
/// PathGuard, risk düşürme engeli ve "Sensitive varsayılan işaretsiz" kuralları
/// ayarlanabilir değildir (plan §3, §9). Panel yalnızca zaman aşımı, paralellik ve
/// rapor tercihlerini tutar.
/// </remarks>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly RuleEditor _ruleEditor;
    private readonly RuleUpdateService _updateService;

    private AppSettings _settings = AppSettings.Default;
    private string _rulesText = string.Empty;
    private string _statusText = string.Empty;
    private bool _isBusy;

    /// <summary>Varsayılan konumları kullanan panel.</summary>
    public SettingsViewModel()
        : this(
            SettingsStore.CreateDefault(),
            RuleEditor.CreateDefault(),
            RuleUpdateService.CreateDefault())
    {
    }

    /// <param name="store">Ayar deposu.</param>
    /// <param name="ruleEditor">Kural düzenleyici.</param>
    /// <param name="updateService">İmzalı kural güncelleme servisi.</param>
    public SettingsViewModel(
        SettingsStore store,
        RuleEditor ruleEditor,
        RuleUpdateService updateService)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(ruleEditor);
        ArgumentNullException.ThrowIfNull(updateService);

        _store = store;
        _ruleEditor = ruleEditor;
        _updateService = updateService;

        SaveSettingsCommand = new RelayCommand(() => _ = SaveSettingsAsync(), () => !IsBusy);
        ValidateRulesCommand = new RelayCommand(() => _ = ValidateRulesAsync(), () => !IsBusy);
        SaveRulesCommand = new RelayCommand(() => _ = SaveRulesAsync(), () => !IsBusy);
        CheckRuleUpdatesCommand = new RelayCommand(
            () => _ = CheckRuleUpdatesAsync(),
            () => !IsBusy && CanCheckRuleUpdates);
    }

    /// <summary>Ayarları kaydeder.</summary>
    public RelayCommand SaveSettingsCommand { get; }

    /// <summary>Kural metnini doğrular; kaydetmez.</summary>
    public RelayCommand ValidateRulesCommand { get; }

    /// <summary>Kural metnini doğrular ve geçerliyse kaydeder.</summary>
    public RelayCommand SaveRulesCommand { get; }

    /// <summary>İmzalı kural kanalını şimdi yoklar (plan §11, Faz 6).</summary>
    public RelayCommand CheckRuleUpdatesCommand { get; }

    /// <summary>Doğrulama ve kaydetme iletileri.</summary>
    public ObservableCollection<string> Messages { get; } = [];

    /// <summary>Seçilebilir rapor biçimleri.</summary>
    public IReadOnlyList<ReportFormat> ReportFormats { get; } =
        [.. Enum.GetValues<ReportFormat>()];

    /// <summary>Ayar dosyasının yolu (kullanıcı nereye yazıldığını görmeli).</summary>
    public string SettingsPath => _store.FilePath;

    /// <summary>Kural dosyasının yolu.</summary>
    public string RulesPath => _ruleEditor.FilePath;

    /// <summary>Hedef başına tarama zaman aşımı (saniye).</summary>
    public int TargetTimeoutSeconds
    {
        get => _settings.TargetTimeoutSeconds;
        set
        {
            if (_settings.TargetTimeoutSeconds == value)
            {
                return;
            }

            _settings = _settings with { TargetTimeoutSeconds = value };
            OnPropertyChanged();
        }
    }

    /// <summary>Eşzamanlı taranacak hedef sayısı (yürütme her zaman sıralıdır).</summary>
    public int ScanParallelism
    {
        get => _settings.ScanParallelism;
        set
        {
            if (_settings.ScanParallelism == value)
            {
                return;
            }

            _settings = _settings with { ScanParallelism = value };
            OnPropertyChanged();
        }
    }

    /// <summary>Rapor kaydetme ve panoya kopyalama biçimi.</summary>
    public ReportFormat ReportFormat
    {
        get => _settings.ReportFormat;
        set
        {
            if (_settings.ReportFormat == value)
            {
                return;
            }

            _settings = _settings with { ReportFormat = value };
            OnPropertyChanged();
        }
    }

    /// <summary>Yürütme sonrası rapor otomatik kaydedilsin mi.</summary>
    public bool AutoSaveReport
    {
        get => _settings.AutoSaveReport;
        set
        {
            if (_settings.AutoSaveReport == value)
            {
                return;
            }

            _settings = _settings with { AutoSaveReport = value };
            OnPropertyChanged();
        }
    }

    /// <summary>Raporların yazılacağı etkin klasör.</summary>
    public string ReportDirectory => _settings.EffectiveReportDirectory;

    /// <summary>
    /// İmzalı kural güncelleme kanalının adresi (plan §11, Faz 6). Boşsa kanal
    /// kullanılmaz.
    /// </summary>
    public string RuleUpdateChannelUrl
    {
        get => _settings.RuleUpdateChannelUrl ?? string.Empty;
        set
        {
            if (RuleUpdateChannelUrl == value)
            {
                return;
            }

            _settings = _settings with
            {
                RuleUpdateChannelUrl = string.IsNullOrWhiteSpace(value) ? null : value
            };

            OnPropertyChanged();
            OnPropertyChanged(nameof(CanCheckRuleUpdates));
            CheckRuleUpdatesCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>
    /// Açılışta kural güncellemesi kontrol edilsin mi. Varsayılan kapalı.
    /// </summary>
    public bool CheckRuleUpdatesOnStartup
    {
        get => _settings.CheckRuleUpdatesOnStartup;
        set
        {
            if (_settings.CheckRuleUpdatesOnStartup == value)
            {
                return;
            }

            _settings = _settings with { CheckRuleUpdatesOnStartup = value };
            OnPropertyChanged();
        }
    }

    /// <summary>Kanal adresi kullanılabilir mi (boş değil ve https).</summary>
    public bool CanCheckRuleUpdates
        => AppSettings.IsUsableChannelUrl(_settings.RuleUpdateChannelUrl);

    /// <summary>
    /// Kanalı şimdi yoklar. Bu, "açılışta kontrol et" ayarından bağımsızdır:
    /// kullanıcı ağ erişimini otomatikleştirmeden elle güncelleme alabilmeli.
    /// </summary>
    public async Task CheckRuleUpdatesAsync()
    {
        IsBusy = true;

        try
        {
            Messages.Clear();

            if (!CanCheckRuleUpdates)
            {
                StatusText = "Kural güncelleme adresi yok veya https değil.";

                return;
            }

            // Elle kontrolde "açılışta kontrol et" ayarı aranmaz; kullanıcı
            // düğmeye basarak zaten isteğini belirtti.
            var result = await _updateService
                .CheckAsync(_settings with { CheckRuleUpdatesOnStartup = true })
                .ConfigureAwait(true);

            StatusText = result.Message;

            if (result.IsWarning)
            {
                Messages.Add("Uyarı · " + result.Message);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Düzenlenen kural JSON'u.</summary>
    public string RulesText
    {
        get => _rulesText;
        set => SetProperty(ref _rulesText, value);
    }

    /// <summary>Panelin durum metni.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>Bir işlem sürüyor mu.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SaveSettingsCommand.RaiseCanExecuteChanged();
                ValidateRulesCommand.RaiseCanExecuteChanged();
                SaveRulesCommand.RaiseCanExecuteChanged();
                CheckRuleUpdatesCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Etkin ayarların kopyası (tarama bunu kullanır).</summary>
    public AppSettings Current => _settings;

    /// <summary>Ayarları ve kural metnini diskten yükler.</summary>
    public async Task LoadAsync()
    {
        IsBusy = true;

        try
        {
            _settings = await _store.LoadAsync().ConfigureAwait(true);
            RulesText = await _ruleEditor.ReadAsync().ConfigureAwait(true);

            Messages.Clear();

            if (_store.LastError is { } error)
            {
                // Bozuk ayar dosyası sessizce yutulmaz.
                Messages.Add(error);
            }

            StatusText = "Ayarlar yüklendi.";

            RaiseAllSettingsChanged();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Ayarları kaydeder.</summary>
    public async Task SaveSettingsAsync()
    {
        IsBusy = true;

        try
        {
            Messages.Clear();

            var saved = await _store.SaveAsync(_settings).ConfigureAwait(true);

            // Aralık dışı değer sessizce kabul edilmez: düzeltilmiş hâli geri okunur
            // ve kullanıcı ne kaydedildiğini görür.
            _settings = _settings.Normalized();
            RaiseAllSettingsChanged();

            StatusText = saved
                ? $"Ayarlar kaydedildi: {_store.FilePath}"
                : _store.LastError ?? "Ayarlar kaydedilemedi.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Kural metnini doğrular; dosyaya dokunmaz.</summary>
    public async Task ValidateRulesAsync()
    {
        IsBusy = true;

        try
        {
            Report(await _ruleEditor.ValidateAsync(RulesText).ConfigureAwait(true), saved: false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Kural metnini doğrular ve geçerliyse kaydeder.</summary>
    public async Task SaveRulesAsync()
    {
        IsBusy = true;

        try
        {
            var validation = await _ruleEditor.SaveAsync(RulesText).ConfigureAwait(true);

            Report(validation, validation.IsValid);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Report(RuleValidation validation, bool saved)
    {
        Messages.Clear();

        foreach (var error in validation.Errors)
        {
            Messages.Add("Hata · " + error);
        }

        foreach (var warning in validation.Warnings)
        {
            Messages.Add("Uyarı · " + warning);
        }

        StatusText = validation.IsValid
            ? saved
                ? $"{validation.TargetCount} hedef doğrulandı ve kaydedildi: {_ruleEditor.FilePath}"
                : $"{validation.TargetCount} hedef doğrulandı. Kaydedilmedi."
            : "Kural metni geçersiz — dosyaya dokunulmadı.";
    }

    private void RaiseAllSettingsChanged()
    {
        OnPropertyChanged(nameof(TargetTimeoutSeconds));
        OnPropertyChanged(nameof(ScanParallelism));
        OnPropertyChanged(nameof(ReportFormat));
        OnPropertyChanged(nameof(AutoSaveReport));
        OnPropertyChanged(nameof(ReportDirectory));
        OnPropertyChanged(nameof(RuleUpdateChannelUrl));
        OnPropertyChanged(nameof(CheckRuleUpdatesOnStartup));
        OnPropertyChanged(nameof(CanCheckRuleUpdates));
        OnPropertyChanged(nameof(Current));
        CheckRuleUpdatesCommand.RaiseCanExecuteChanged();
    }
}

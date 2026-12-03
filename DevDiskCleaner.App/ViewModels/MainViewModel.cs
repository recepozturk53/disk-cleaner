using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DevDiskCleaner.App.Services;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// Kabuğun durumu: sürücü seçimi → tarama → sonuç ağacı (plan §7 adım 1-3).
/// </summary>
/// <remarks>
/// ★ Faz 2 çıktısı tarayan ve raporlayan, <b>hiçbir şey silmeyen</b> uygulamadır.
/// Bu sınıfta silme çağrısı yoktur; yürütme Faz 3'te gelir.
/// </remarks>
public sealed class MainViewModel : ObservableObject
{
    private readonly RuleLoader _ruleLoader;
    private readonly PlanBuilder _planBuilder;
    private CancellationTokenSource? _scanCancellation;

    private ShellStep _step = ShellStep.Welcome;
    private DriveViewModel? _selectedDrive;
    private string _statusText = string.Empty;
    private string _progressText = string.Empty;
    private double _progressValue;
    private string _totalText = string.Empty;
    private string _warningText = string.Empty;
    private bool _isScanning;

    /// <summary>Üretim bağımlılıklarıyla kurar.</summary>
    public MainViewModel()
        : this(RuleLoader.CreateDefault(), new PlanBuilder(new DirectoryScanner(new Win32DiskUsageReader())))
    {
    }

    /// <param name="ruleLoader">Kural yükleyici.</param>
    /// <param name="planBuilder">Plan üretici.</param>
    public MainViewModel(RuleLoader ruleLoader, PlanBuilder planBuilder)
    {
        ArgumentNullException.ThrowIfNull(ruleLoader);
        ArgumentNullException.ThrowIfNull(planBuilder);

        _ruleLoader = ruleLoader;
        _planBuilder = planBuilder;

        Drives = [.. DriveViewModel.LoadAll()];
        SelectedDrive = Drives.FirstOrDefault();

        ScanCommand = new RelayCommand(() => _ = ScanAsync(), () => !IsScanning);
        CancelCommand = new RelayCommand(CancelScan, () => IsScanning);
        RescanCommand = new RelayCommand(() => _ = ScanAsync(), () => !IsScanning);
    }

    /// <summary>Makinedeki sabit sürücüler.</summary>
    public IReadOnlyList<DriveViewModel> Drives { get; }

    /// <summary>Sonuç ağacı; tarama bitene kadar boştur.</summary>
    public ObservableCollection<CategoryViewModel> Categories { get; } = [];

    /// <summary>Kural yüklemede atlananlar — "hedef yok" ile karıştırılmaz.</summary>
    public ObservableCollection<string> Issues { get; } = [];

    /// <summary>Taramayı başlatır.</summary>
    public RelayCommand ScanCommand { get; }

    /// <summary>Süren taramayı iptal eder.</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Sonuç ekranından yeniden taramayı başlatır.</summary>
    public RelayCommand RescanCommand { get; }

    /// <summary>Gösterilen adım.</summary>
    public ShellStep Step
    {
        get => _step;
        private set
        {
            if (SetProperty(ref _step, value))
            {
                OnPropertyChanged(nameof(IsWelcomeVisible));
                OnPropertyChanged(nameof(IsScanningVisible));
                OnPropertyChanged(nameof(IsResultsVisible));
            }
        }
    }

    /// <summary>Sürücü seçimi ekranı görünür mü?</summary>
    public bool IsWelcomeVisible => Step == ShellStep.Welcome;

    /// <summary>Tarama ekranı görünür mü?</summary>
    public bool IsScanningVisible => Step == ShellStep.Scanning;

    /// <summary>Sonuç ekranı görünür mü?</summary>
    public bool IsResultsVisible => Step == ShellStep.Results;

    /// <summary>Seçili sürücü.</summary>
    public DriveViewModel? SelectedDrive
    {
        get => _selectedDrive;
        set => SetProperty(ref _selectedDrive, value);
    }

    /// <summary>Durum satırı.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>Tarama sırasında gösterilen ilerleme metni.</summary>
    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    /// <summary>İlerleme çubuğu değeri (0-100).</summary>
    public double ProgressValue
    {
        get => _progressValue;
        private set => SetProperty(ref _progressValue, value);
    }

    /// <summary>Sonuç ekranındaki toplam satırı.</summary>
    public string TotalText
    {
        get => _totalText;
        private set => SetProperty(ref _totalText, value);
    }

    /// <summary>
    /// Ölçülemeyen hedefler ve iptal uyarısı. Boş değilse UI kullanıcıyı uyarır:
    /// raporlanan toplam eksik olabilir.
    /// </summary>
    public string WarningText
    {
        get => _warningText;
        private set
        {
            if (SetProperty(ref _warningText, value))
            {
                OnPropertyChanged(nameof(HasWarning));
            }
        }
    }

    /// <summary>Uyarı satırı gösterilecek mi?</summary>
    public bool HasWarning => WarningText.Length > 0;

    /// <summary>Tarama sürüyor mu?</summary>
    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                ScanCommand.RaiseCanExecuteChanged();
                CancelCommand.RaiseCanExecuteChanged();
                RescanCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Kuralları yükler, hedefleri tarar ve sonuç ağacını doldurur. Silme yapmaz.
    /// </summary>
    public async Task ScanAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        Step = ShellStep.Scanning;
        Categories.Clear();
        Issues.Clear();
        WarningText = string.Empty;
        ProgressValue = 0;
        ProgressText = "Kurallar yükleniyor...";
        StatusText = "Tarama sürüyor — hiçbir şey silinmiyor.";

        using var cancellation = new CancellationTokenSource();
        _scanCancellation = cancellation;

        try
        {
            var ruleSet = await _ruleLoader.LoadAsync(cancellation.Token).ConfigureAwait(true);

            // IProgress geri çağrımı UI iş parçacığına gönderilir; Progress<T>
            // kurulduğu bağlamı yakalar, bu yüzden burada oluşturuluyor.
            var progress = new Progress<PlanProgress>(report =>
            {
                ProgressValue = report.TotalTargets == 0
                    ? 0
                    : 100.0 * report.CompletedTargets / report.TotalTargets;

                ProgressText =
                    $"{report.CurrentTargetName} tarandı ({report.CompletedTargets}/{report.TotalTargets})"
                    + $" · şu ana kadar {ByteFormatter.Format(report.AllocatedBytesSoFar)}";
            });

            var plan = await _planBuilder
                .BuildAsync(ruleSet, progress, targetTimeout: null, cancellation.Token)
                .ConfigureAwait(true);

            Show(plan);
        }
        catch (OperationCanceledException)
        {
            Step = ShellStep.Welcome;
            StatusText = "Tarama iptal edildi.";
        }
        finally
        {
            _scanCancellation = null;
            IsScanning = false;
        }
    }

    private void CancelScan() => _scanCancellation?.Cancel();

    private void Show(CleanupPlan plan)
    {
        foreach (var category in plan.Categories)
        {
            Categories.Add(new CategoryViewModel(category));
        }

        foreach (var issue in plan.Issues)
        {
            Issues.Add(issue.TargetId is null
                ? $"{issue.Source}: {issue.Reason}"
                : $"{issue.Source} · {issue.TargetId}: {issue.Reason}");
        }

        TotalText =
            $"{plan.Categories.Sum(category => category.Targets.Count)} hedef · "
            + $"{ByteFormatter.Format(plan.TotalAllocatedBytes)} · "
            + $"{plan.TotalFileCount} dosya";

        var warnings = new List<string>();

        if (plan.Cancelled)
        {
            warnings.Add("Tarama iptal edildi — sonuç kısmi.");
        }

        var unreliable = plan.UnreliableTargets.Count();

        if (unreliable > 0)
        {
            warnings.Add(
                $"{unreliable} hedef tam ölçülemedi (kilit, erişim reddi veya zaman aşımı). "
                + "Bu bir \"0 bayt\" sonucu değildir.");
        }

        WarningText = string.Join(" ", warnings);
        StatusText = "Tarama bitti. Bu sürüm hiçbir şey silmez — silme Faz 3'te gelir.";
        Step = ShellStep.Results;
    }
}

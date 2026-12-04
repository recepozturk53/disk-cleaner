using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DevDiskCleaner.App.Services;
using DevDiskCleaner.Core.Detectors;
using DevDiskCleaner.Core.Elevation;
using DevDiskCleaner.Core.Execution;
using DevDiskCleaner.Core.Planning;
using DevDiskCleaner.Core.Reporting;
using DevDiskCleaner.Core.Rules;
using DevDiskCleaner.Core.Safety;
using DevDiskCleaner.Core.Scanning;

namespace DevDiskCleaner.App.ViewModels;

/// <summary>
/// Kabuğun durumu: sürücü seçimi → tarama → sonuç ağacı → onay → yürütme → rapor
/// (plan §7'nin tamamı).
/// </summary>
/// <remarks>
/// ★ Silme yolu tek: <see cref="CleanupSelection"/> oluşturulur, onay kapısından
/// geçer, <see cref="ICleanupExecutor"/>'a verilir. UI'da başka silme çağrısı yoktur
/// ve serbest yol girilemez (plan §3).
/// </remarks>
public sealed class MainViewModel : ObservableObject
{
    private readonly RuleLoader _ruleLoader;
    private readonly PlanBuilder _planBuilder;
    private readonly Func<CleanupPlan, ICleanupExecutor> _executorFactory;

    private CancellationTokenSource? _scanCancellation;
    private CancellationTokenSource? _executionCancellation;
    private CleanupPlan _plan = CleanupPlan.Empty;
    private ExecutionReport? _lastReport;
    private ShellStep _stepBeforeSettings = ShellStep.Welcome;

    private ShellStep _step = ShellStep.Welcome;
    private DriveViewModel? _selectedDrive;
    private string _statusText = string.Empty;
    private string _progressText = string.Empty;
    private double _progressValue;
    private string _totalText = string.Empty;
    private string _warningText = string.Empty;
    private string _selectionText = string.Empty;
    private string _confirmationInput = string.Empty;
    private string _reportText = string.Empty;
    private string _journalPath = string.Empty;
    private bool _isScanning;
    private bool _isExecuting;
    private bool _proceedThroughLocks;

    /// <summary>Üretim bağımlılıklarıyla kurar.</summary>
    public MainViewModel()
        : this(
            RuleLoader.CreateDefault(),
            new PlanBuilder(
                new DirectoryScanner(new Win32DiskUsageReader()),
                maxParallelTargets: null,
                // Detector'lar olmadan Moderate/Sensitive hedefler kararsız kalır
                // ve silinmez (plan §5).
                DetectorRegistry.CreateDefault()),
            CreateDefaultExecutor)
    {
    }

    /// <param name="ruleLoader">Kural yükleyici.</param>
    /// <param name="planBuilder">Plan üretici.</param>
    /// <param name="executorFactory">
    /// Plandan yürütücü üreten fabrika. ★ Guard'ın kapsamı plandaki hedeflerden
    /// türetildiği için yürütücü plan hazır olmadan kurulamaz.
    /// </param>
    public MainViewModel(
        RuleLoader ruleLoader,
        PlanBuilder planBuilder,
        Func<CleanupPlan, ICleanupExecutor>? executorFactory = null)
    {
        ArgumentNullException.ThrowIfNull(ruleLoader);
        ArgumentNullException.ThrowIfNull(planBuilder);

        _ruleLoader = ruleLoader;
        _planBuilder = planBuilder;
        _executorFactory = executorFactory ?? CreateDefaultExecutor;

        Drives = [.. DriveViewModel.LoadAll()];
        SelectedDrive = Drives.FirstOrDefault();

        ScanCommand = new RelayCommand(() => _ = ScanAsync(), () => !IsScanning);
        CancelCommand = new RelayCommand(CancelScan, () => IsScanning);
        RescanCommand = new RelayCommand(() => _ = ScanAsync(), () => !IsScanning && !IsExecuting);
        ReviewCommand = new RelayCommand(GoToConfirm, CanReview);
        BackToResultsCommand = new RelayCommand(() => Step = ShellStep.Results, () => !IsExecuting);
        ExecuteCommand = new RelayCommand(() => _ = ExecuteAsync(), CanExecute);
        CancelExecutionCommand = new RelayCommand(CancelExecution, () => IsExecuting);

        CopyReportCommand = new RelayCommand(CopyReport, () => HasExportableReport);
        SaveReportCommand = new RelayCommand(() => _ = SaveReportAsync(), () => HasExportableReport);
        OpenSettingsCommand = new RelayCommand(() => _ = OpenSettingsAsync(), () => !IsScanning && !IsExecuting);
        CloseSettingsCommand = new RelayCommand(CloseSettings, () => Step == ShellStep.Settings);
        OpenJournalCommand = new RelayCommand(OpenJournal, () => JournalPath.Length > 0);
    }

    /// <summary>Ayarlar ve kural düzenleyici paneli (Faz 5).</summary>
    public SettingsViewModel Settings { get; } = new();

    /// <summary>Raporu panoya kopyalar.</summary>
    public RelayCommand CopyReportCommand { get; }

    /// <summary>Raporu dosyaya kaydeder.</summary>
    public RelayCommand SaveReportCommand { get; }

    /// <summary>Ayarlar panelini açar.</summary>
    public RelayCommand OpenSettingsCommand { get; }

    /// <summary>Ayarlar panelini kapatır ve önceki adıma döner.</summary>
    public RelayCommand CloseSettingsCommand { get; }

    /// <summary>Günlük dosyasını varsayılan uygulamada açar.</summary>
    public RelayCommand OpenJournalCommand { get; }

    /// <summary>Ayar panelinin görünür olup olmadığı.</summary>
    public bool IsSettingsVisible => Step == ShellStep.Settings;

    /// <summary>
    /// Dışa aktarılacak bir rapor var mı: onay ekranında dry-run, rapor ekranında
    /// sonuç raporu.
    /// </summary>
    public bool HasExportableReport =>
        Step is ShellStep.Results or ShellStep.Confirm or ShellStep.Report;

    /// <summary>Makinedeki sabit sürücüler.</summary>
    public IReadOnlyList<DriveViewModel> Drives { get; }

    /// <summary>Sonuç ağacı; tarama bitene kadar boştur.</summary>
    public ObservableCollection<CategoryViewModel> Categories { get; } = [];

    /// <summary>Kural yüklemede atlananlar — "hedef yok" ile karıştırılmaz.</summary>
    public ObservableCollection<string> Issues { get; } = [];

    /// <summary>Onay ekranında listelenen, silinecek hedeflerin özeti.</summary>
    public ObservableCollection<string> ConfirmationLines { get; } = [];

    /// <summary>Yürütme raporundaki satırlar.</summary>
    public ObservableCollection<string> ReportLines { get; } = [];

    /// <summary>Taramayı başlatır.</summary>
    public RelayCommand ScanCommand { get; }

    /// <summary>Süren taramayı iptal eder.</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Sonuç ekranından yeniden taramayı başlatır.</summary>
    public RelayCommand RescanCommand { get; }

    /// <summary>Sonuç ekranından onay ekranına geçer.</summary>
    public RelayCommand ReviewCommand { get; }

    /// <summary>Onay ekranından sonuç ağacına döner.</summary>
    public RelayCommand BackToResultsCommand { get; }

    /// <summary>★ Silmeyi başlatır. Onay kapısı geçilmeden çalışmaz.</summary>
    public RelayCommand ExecuteCommand { get; }

    /// <summary>Süren silmeyi iptal eder.</summary>
    public RelayCommand CancelExecutionCommand { get; }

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
                OnPropertyChanged(nameof(IsConfirmVisible));
                OnPropertyChanged(nameof(IsExecutingVisible));
                OnPropertyChanged(nameof(IsReportVisible));
                OnPropertyChanged(nameof(IsSettingsVisible));
                OnPropertyChanged(nameof(HasExportableReport));

                CopyReportCommand.RaiseCanExecuteChanged();
                SaveReportCommand.RaiseCanExecuteChanged();
                CloseSettingsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Sürücü seçimi ekranı görünür mü?</summary>
    public bool IsWelcomeVisible => Step == ShellStep.Welcome;

    /// <summary>Tarama ekranı görünür mü?</summary>
    public bool IsScanningVisible => Step == ShellStep.Scanning;

    /// <summary>Sonuç ekranı görünür mü?</summary>
    public bool IsResultsVisible => Step == ShellStep.Results;

    /// <summary>Onay ekranı görünür mü?</summary>
    public bool IsConfirmVisible => Step == ShellStep.Confirm;

    /// <summary>Silme ekranı görünür mü?</summary>
    public bool IsExecutingVisible => Step == ShellStep.Executing;

    /// <summary>Rapor ekranı görünür mü?</summary>
    public bool IsReportVisible => Step == ShellStep.Report;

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

    /// <summary>Tarama/silme sırasında gösterilen ilerleme metni.</summary>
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

    /// <summary>Seçimin canlı özeti: kaç hedef, ne kadar yer.</summary>
    public string SelectionText
    {
        get => _selectionText;
        private set => SetProperty(ref _selectionText, value);
    }

    /// <summary>
    /// Kullanıcının yazdığı onay metni. Hassas hedef seçiliyse
    /// <see cref="CleanupSelection.RequiredConfirmationWord"/> yazılmadan silme başlamaz.
    /// </summary>
    public string ConfirmationInput
    {
        get => _confirmationInput;
        set
        {
            if (SetProperty(ref _confirmationInput, value))
            {
                OnPropertyChanged(nameof(ConfirmationRejectionText));
                OnPropertyChanged(nameof(HasConfirmationRejection));
                ExecuteCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Hassas hedef seçili mi? UI yazılı onay alanını yalnızca o zaman gösterir.</summary>
    public bool RequiresTypedConfirmation => BuildSelection().RequiresTypedConfirmation;

    /// <summary>Yazılması gereken onay kelimesi.</summary>
    public static string RequiredConfirmationWord => CleanupSelection.RequiredConfirmationWord;

    /// <summary>Seçim neden yürütülemiyor? Yürütülebiliyorsa boş.</summary>
    public string ConfirmationRejectionText => BuildSelection().RejectionReason ?? string.Empty;

    /// <summary>Ret sebebi gösterilecek mi?</summary>
    public bool HasConfirmationRejection => ConfirmationRejectionText.Length > 0;

    /// <summary>
    /// Kilitli hedeflerde kilide rağmen devam edilsin mi? Varsayılan <c>false</c>
    /// (atla). ★ Uygulama hiçbir koşulda süreç öldürmez (plan §8).
    /// </summary>
    public bool ProceedThroughLocks
    {
        get => _proceedThroughLocks;
        set => SetProperty(ref _proceedThroughLocks, value);
    }

    /// <summary>Yürütme raporunun özet satırı.</summary>
    public string ReportText
    {
        get => _reportText;
        private set => SetProperty(ref _reportText, value);
    }

    /// <summary>Günlük dosyasının yolu; kullanıcı ne silindiğini buradan görebilir.</summary>
    public string JournalPath
    {
        get => _journalPath;
        private set => SetProperty(ref _journalPath, value);
    }

    /// <summary>Tarama sürüyor mu?</summary>
    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                RefreshCommands();
            }
        }
    }

    /// <summary>Silme sürüyor mu?</summary>
    public bool IsExecuting
    {
        get => _isExecuting;
        private set
        {
            if (SetProperty(ref _isExecuting, value))
            {
                RefreshCommands();
            }
        }
    }

    /// <summary>
    /// Kuralları yükler, hedefleri tarar ve sonuç ağacını doldurur. Silme yapmaz.
    /// </summary>
    public async Task ScanAsync()
    {
        if (IsScanning || IsExecuting)
        {
            return;
        }

        IsScanning = true;
        Step = ShellStep.Scanning;
        Categories.Clear();
        Issues.Clear();
        ReportLines.Clear();
        ConfirmationLines.Clear();
        ConfirmationInput = string.Empty;
        WarningText = string.Empty;
        ReportText = string.Empty;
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

            // Hedef başına zaman aşımı ayarlardan gelir. ★ Tarama paralelliği
            // PlanBuilder kurulurken sabitlenir; ayardan gelen değer uygulamanın
            // sonraki açılışında etkili olur. Bunu sessizce yok saymak yerine
            // kullanıcıya ayar panelinde yazıyoruz.
            var plan = await _planBuilder
                .BuildAsync(ruleSet, progress, Settings.Current.TargetTimeout, cancellation.Token)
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

    /// <summary>
    /// ★ Onaylanmış seçimi yürütür. Onay kapısı <see cref="CleanupSelection"/>
    /// içindedir; buradan atlanamaz.
    /// </summary>
    public async Task ExecuteAsync()
    {
        if (IsExecuting || IsScanning)
        {
            return;
        }

        var selection = BuildSelection();

        if (!selection.IsApproved)
        {
            // Normalde komut devre dışıdır; yine de sessizce silmeye başlamayız.
            StatusText = selection.RejectionReason ?? "Seçim onaylanmadı.";
            return;
        }

        IsExecuting = true;
        Step = ShellStep.Executing;
        ReportLines.Clear();
        ProgressValue = 0;
        ProgressText = "Silme başlıyor...";
        StatusText = "Silme sürüyor. İptal edilirse o ana kadarki iş kalıcıdır.";

        using var cancellation = new CancellationTokenSource();
        _executionCancellation = cancellation;

        try
        {
            var executor = _executorFactory(_plan);

            var progress = new Progress<ExecutionProgress>(report =>
            {
                ProgressValue = report.TotalTargets == 0
                    ? 0
                    : 100.0 * report.CompletedTargets / report.TotalTargets;

                ProgressText =
                    $"{report.CurrentTargetName} ({report.CompletedTargets}/{report.TotalTargets})"
                    + $" · boşaltılan {ByteFormatter.Format(report.FreedBytesSoFar)}";
            });

            var report = await executor
                .ExecuteAsync(selection, progress, cancellation.Token)
                .ConfigureAwait(true);

            ShowReport(report);
        }
        catch (InvalidOperationException exception)
        {
            Step = ShellStep.Confirm;
            StatusText = exception.Message;
        }
        finally
        {
            _executionCancellation = null;
            IsExecuting = false;
        }
    }

    /// <summary>
    /// Kullanıcının işaretlediği hedeflerden seçimi kurar. Yürütmeye yalnızca bu
    /// nesne girer.
    /// </summary>
    public CleanupSelection BuildSelection()
    {
        var selected = Categories
            .SelectMany(category => category.Targets)
            .Where(target => target.IsSelected)
            .ToArray();

        // ★ Tek tek onay isteyen hedefler için onaylanan öğeler ayrı taşınır
        // (plan §5): hedefi işaretlemek içindeki her şeyi onaylamak değildir.
        var approvedItems = selected
            .Where(target => target.NeedsItemizedConsent)
            .ToDictionary(
                target => target.Scanned.Target.Id,
                target => target.ApprovedItemIds,
                StringComparer.OrdinalIgnoreCase);

        return new CleanupSelection(
            selected.Select(target => target.Scanned),
            ConfirmationInput,
            ProceedThroughLocks ? LockPolicy.ProceedAnyway : LockPolicy.Skip,
            approvedItems);
    }

    private static ICleanupExecutor CreateDefaultExecutor(CleanupPlan plan)
    {
        // ★ Guard'ın kapsamı plandaki hedeflerin yollarından türetilir: kapsam
        // dışında kalan hiçbir yol silinemez (plan §3).
        var guard = new PathGuard(PlanBuilder.CreateScope(
            plan.Targets.Select(target => target.Target)));

        // Yönetici gerektiren hedefler ayrı, yükseltilmiş yardımcı sürece devredilir
        // (plan §9). Uygulamanın kendisi asInvoker olarak kalır.
        var elevation = new NamedPipeElevationBroker(
            new ElevatedProcessLauncher(),
            FileRuleProvider.DefaultUserRulesPath);

        return new CleanupRunner(
            new FileSystemExecutor(guard, new Win32DiskUsageReader()),
            new CommandExecutor(),
            new PreflightChecks(guard, new RestartManagerLockDetector()),
            ExecutionJournal.CreateDefault(),
            new DriveFreeSpaceReader(),
            elevation);
    }

    private bool CanReview() => !IsScanning
        && !IsExecuting
        && Categories.SelectMany(category => category.Targets).Any(target => target.IsSelected);

    private bool CanExecute() => !IsScanning && !IsExecuting && BuildSelection().IsApproved;

    private void GoToConfirm()
    {
        ConfirmationLines.Clear();

        var selection = BuildSelection();

        foreach (var scanned in selection.Targets)
        {
            // Onay ekranı hedefin adını, boyutunu ve NE KAYBEDİLECEĞİNİ gösterir:
            // kullanıcı sonucu bilmeden onay vermemeli (kabul kriteri 8).
            ConfirmationLines.Add(
                $"{scanned.Target.DisplayName} · {ByteFormatter.Format(scanned.AllocatedBytes)}"
                + $" · {scanned.Target.Consequence}");
        }

        foreach (var elevated in selection.ElevationRequired)
        {
            // Kullanıcı UAC istemini neden göreceğini önceden bilmeli; istem
            // sürpriz olmamalı.
            ConfirmationLines.Add(
                $"🛡 {elevated.Target.DisplayName}: yönetici yetkisi gerekir — "
                + "onayladığınızda Windows yönetici izni isteyecek. "
                + "İzin vermezseniz yalnızca bu hedef atlanır.");
        }

        Step = ShellStep.Confirm;
        StatusText = "Onay ekranı. Silme geri alınamaz.";

        OnPropertyChanged(nameof(RequiresTypedConfirmation));
        OnPropertyChanged(nameof(ConfirmationRejectionText));
        OnPropertyChanged(nameof(HasConfirmationRejection));
        ExecuteCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Dışa aktarılacak raporu üretir: sonuç raporu varsa onu, yoksa seçimin
    /// dry-run raporunu (plan §7 adım 4).
    /// </summary>
    private string BuildExportText()
    {
        var format = Settings.Current.ReportFormat;

        return _lastReport is { } report && Step == ShellStep.Report
            ? ReportWriter.WriteResult(report, format)
            : ReportWriter.WriteDryRun(BuildSelection(), format);
    }

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(BuildExportText());
            StatusText = "Rapor panoya kopyalandı.";
        }
        catch (ExternalException exception)
        {
            // Pano başka bir süreç tarafından kilitli olabilir; bu bir çökme sebebi
            // değil, bir bilgi.
            StatusText = "Rapor panoya kopyalanamadı: " + exception.Message;
        }
    }

    private async Task SaveReportAsync()
    {
        var format = Settings.Current.ReportFormat;
        var directory = Settings.Current.EffectiveReportDirectory;
        var path = Path.Combine(directory, ReportWriter.SuggestFileName(format));

        try
        {
            await ReportWriter.WriteToFileAsync(path, BuildExportText()).ConfigureAwait(true);

            StatusText = "Rapor kaydedildi: " + path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusText = "Rapor kaydedilemedi: " + exception.Message;
        }
    }

    private async Task OpenSettingsAsync()
    {
        _stepBeforeSettings = Step == ShellStep.Settings ? _stepBeforeSettings : Step;

        await Settings.LoadAsync().ConfigureAwait(true);

        Step = ShellStep.Settings;
        StatusText = "Ayarlar ve kural düzenleyici. Buradan hiçbir şey silinmez.";
    }

    private void CloseSettings()
    {
        Step = _stepBeforeSettings;
        StatusText = string.Empty;
    }

    private void OpenJournal()
    {
        if (JournalPath.Length == 0 || !File.Exists(JournalPath))
        {
            StatusText = "Günlük dosyası henüz yok.";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(JournalPath) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            StatusText = "Günlük açılamadı: " + exception.Message;
        }
    }

    private void CancelScan() => _scanCancellation?.Cancel();

    private void CancelExecution() => _executionCancellation?.Cancel();

    private void RefreshCommands()
    {
        ScanCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        RescanCommand.RaiseCanExecuteChanged();
        ReviewCommand.RaiseCanExecuteChanged();
        BackToResultsCommand.RaiseCanExecuteChanged();
        ExecuteCommand.RaiseCanExecuteChanged();
        CancelExecutionCommand.RaiseCanExecuteChanged();
    }

    private void OnSelectionChanged()
    {
        var selection = BuildSelection();

        SelectionText = selection.Targets.Count == 0
            ? "Seçili hedef yok."
            : $"{selection.Targets.Count} hedef seçili · "
              + $"tahmini kazanç {ByteFormatter.Format(selection.EstimatedAllocatedBytes)}";

        ReviewCommand.RaiseCanExecuteChanged();
        ExecuteCommand.RaiseCanExecuteChanged();

        OnPropertyChanged(nameof(RequiresTypedConfirmation));
        OnPropertyChanged(nameof(ConfirmationRejectionText));
        OnPropertyChanged(nameof(HasConfirmationRejection));
    }

    private void Show(CleanupPlan plan)
    {
        _plan = plan;

        foreach (var category in plan.Categories)
        {
            Categories.Add(new CategoryViewModel(category, OnSelectionChanged));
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
        StatusText = "Tarama bitti. Silmek istediğiniz hedefleri işaretleyin.";
        Step = ShellStep.Results;

        OnSelectionChanged();
    }

    private void ShowReport(ExecutionReport report)
    {
        _lastReport = report;

        var byId = Categories
            .SelectMany(category => category.Targets)
            .ToDictionary(target => target.Scanned.Target.Id, StringComparer.Ordinal);

        foreach (var result in report.Results)
        {
            var line = DescribeOutcome(result);

            ReportLines.Add($"{result.Target.DisplayName}: {line}");

            if (byId.TryGetValue(result.Target.Id, out var view))
            {
                view.OutcomeText = line;
            }
        }

        if (report.MeasuredFreeSpaceDelta is { } delta)
        {
            // Ölçülen fark, toplanan kazançtan ayrı gösterilir: arka plandaki başka
            // süreçler de disk kullanır, ikisi birbirini tutmaz.
            ReportLines.Add(
                $"Diskte ölçülen değişim: {ByteFormatter.Format(Math.Max(delta, 0))}"
                + (delta < 0 ? " (başka süreçler de disk kullandı)" : string.Empty));
        }
        else
        {
            ReportLines.Add("Diskte ölçülen değişim okunamadı — bu bir \"0 bayt\" sonucu değildir.");
        }

        var blocked = report.BlockedByGuard.Count();

        ReportText =
            $"{ByteFormatter.Format(report.TotalFreedBytes)} boşaltıldı · "
            + $"{report.TotalDeletedFileCount} dosya silindi";

        var notes = new List<string>();

        if (report.Cancelled)
        {
            notes.Add("Yürütme iptal edildi — kalan hedeflere dokunulmadı.");
        }

        if (report.TotalFailedFileCount > 0)
        {
            notes.Add($"{report.TotalFailedFileCount} yol silinemedi (kilit veya erişim reddi).");
        }

        if (blocked > 0)
        {
            notes.Add($"{blocked} hedef güvenlik kontrolünde reddedildi ve silinmedi.");
        }

        WarningText = string.Join(" ", notes);
        JournalPath = ExecutionJournal.CreateDefault().Path;
        OpenJournalCommand.RaiseCanExecuteChanged();
        StatusText = "Silme bitti. Ne yapıldığı günlüğe yazıldı.";
        Step = ShellStep.Report;
    }

    private static string DescribeOutcome(TargetExecutionResult result)
    {
        var head = result.Outcome switch
        {
            CleanupOutcome.Succeeded =>
                $"{ByteFormatter.Format(result.FreedBytes)} boşaltıldı ({result.DeletedFileCount} dosya)",
            CleanupOutcome.PartiallySucceeded =>
                $"kısmen temizlendi — {ByteFormatter.Format(result.FreedBytes)}, "
                + $"{result.FailedFileCount} yol silinemedi",
            CleanupOutcome.Skipped => "atlandı",
            CleanupOutcome.NotFound => "yok (silinecek bir şey kalmamış)",
            CleanupOutcome.BlockedByGuard => "güvenlik kontrolü reddetti — silinmedi",
            CleanupOutcome.Failed => "silinemedi",
            CleanupOutcome.Cancelled => "iptal edildi — dokunulmadı",
            _ => result.Outcome.ToString()
        };

        var fallback = result.UsedFallback
            ? " · araç komutu çalışmadı, klasör elle boşaltıldı"
            : string.Empty;

        return result.Detail is null ? head + fallback : $"{head}{fallback} · {result.Detail}";
    }
}

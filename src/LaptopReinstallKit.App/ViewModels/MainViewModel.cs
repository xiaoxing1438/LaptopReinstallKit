using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Services;
using LaptopReinstallKit.Modules;
using LaptopReinstallKit.Modules.Infrastructure;

namespace LaptopReinstallKit.App.ViewModels;

public sealed record ProfileOption(string DisplayName, string FilePath)
{
    public override string ToString() => DisplayName;
}

public sealed record StrategyOption(string DisplayName, GlobalInstallStrategy Value)
{
    public override string ToString() => DisplayName;
}

public sealed class TaskItemViewModel : INotifyPropertyChanged
{
    private readonly Action _onSelectionChanged;
    private bool _isSelected;
    private TaskCheckStatus _checkStatus = TaskCheckStatus.Unknown;
    private string _statusText = "待检测";
    private string _detailText;

    public TaskItemViewModel(TaskMetadata metadata, bool isSelected, Action onSelectionChanged)
    {
        Metadata = metadata;
        _isSelected = isSelected;
        _onSelectionChanged = onSelectionChanged;
        _detailText = metadata.Description;
    }

    public TaskMetadata Metadata { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
            _onSelectionChanged();
        }
    }

    public TaskCheckStatus CheckStatus
    {
        get => _checkStatus;
        set
        {
            _checkStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusTone));
        }
    }

    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    public string DetailText
    {
        get => _detailText;
        set { _detailText = value; OnPropertyChanged(); }
    }

    public string StatusTone => CheckStatus switch
    {
        TaskCheckStatus.Applied => "Success",
        TaskCheckStatus.PartiallyApplied => "Warning",
        TaskCheckStatus.Error => "Danger",
        TaskCheckStatus.NotApplied => "Neutral",
        _ => "Neutral"
    };

    public string RiskDisplay => Metadata.RiskLevel switch
    {
        RiskLevel.Safe => "安全",
        RiskLevel.Moderate => "中等风险",
        RiskLevel.Advanced => "高级",
        _ => Metadata.RiskLevel.ToString()
    };

    public string RiskTone => Metadata.RiskLevel switch
    {
        RiskLevel.Safe => "Info",
        RiskLevel.Moderate => "Warning",
        RiskLevel.Advanced => "Danger",
        _ => "Neutral"
    };

    public bool RequiresAdmin => Metadata.RequiresAdmin;
    public bool SupportsRevert => Metadata.SupportsRevert;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class SoftwareItemViewModel : INotifyPropertyChanged
{
    private readonly Action _onSelectionChanged;
    private bool _isSelected;
    private string _statusText = "未检测";
    private string _statusTone = "Neutral";

    public SoftwareItemViewModel(SoftwareItemConfig config, Action onSelectionChanged)
    {
        Config = config;
        _isSelected = config.Enabled;
        _onSelectionChanged = onSelectionChanged;
    }

    public SoftwareItemConfig Config { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            Config.Enabled = value;
            OnPropertyChanged();
            _onSelectionChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    public string StatusTone
    {
        get => _statusTone;
        set { _statusTone = value; OnPropertyChanged(); }
    }

    public string SourceDisplay => Config.Source switch
    {
        SoftwareSourceMode.Hybrid => "Winget + 本地",
        SoftwareSourceMode.Winget => "Winget",
        SoftwareSourceMode.Local => "本地离线",
        _ => Config.Source.ToString()
    };

    public string MetaLine
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Config.WingetId)) parts.Add($"Winget: {Config.WingetId}");
            if (!string.IsNullOrWhiteSpace(Config.LocalInstaller?.FileName)) parts.Add($"离线包: {Config.LocalInstaller.FileName}");
            return parts.Count > 0 ? string.Join("  ·  ", parts) : Config.Id;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly string _baseDirectory;
    private readonly RuntimeServices _services;
    private SetupProfile _currentProfile = new();
    private ProfileOption? _selectedProfileOption;
    private StrategyOption _selectedStrategy;
    private RunBackupSummary? _selectedBackupRun;
    private string _activeSection = "Overview";
    private string _softwareSearchText = string.Empty;
    private string _tweakSearchText = string.Empty;
    private bool _onlyPendingTweaks;
    private bool _isLogDrawerOpen;
    private bool _isBusy;
    private string _profilePath = string.Empty;
    private string _statusMessage = "就绪 — 可先扫描现状或查看演练计划";
    private List<string> _lastFailedIds = [];

    public MainViewModel()
    {
        _baseDirectory = ResolveWorkspaceRoot();
        _services = ModuleRegistry.CreateRuntimeServices(_baseDirectory);

        InstallStrategies =
        [
            new StrategyOption("优先 Winget（失败自动走本地）", GlobalInstallStrategy.PreferWinget),
            new StrategyOption("优先本地离线包（缺失走 Winget）", GlobalInstallStrategy.PreferLocal),
            new StrategyOption("仅使用本地离线包（无网装机）", GlobalInstallStrategy.LocalOnly)
        ];
        _selectedStrategy = InstallStrategies[0];
    }

    public string BaseDirectory => _baseDirectory;
    public bool IsAdmin => WindowsSystemRestorePointService.IsRunningAsAdministrator();
    public string ElevationBadgeText => IsAdmin ? "管理员模式" : "标准用户 · 点此提权";
    public string ElevationTone => IsAdmin ? "Success" : "Warning";

    public ObservableCollection<ProfileOption> AvailableProfiles { get; } = [];
    public IReadOnlyList<StrategyOption> InstallStrategies { get; }

    public ObservableCollection<SoftwareItemViewModel> SoftwareItems { get; } = [];
    public ObservableCollection<SoftwareItemViewModel> FilteredSoftwareItems { get; } = [];

    public ObservableCollection<TaskItemViewModel> SystemTweakTasks { get; } = [];
    public ObservableCollection<TaskItemViewModel> FilteredSystemTweakTasks { get; } = [];

    public ObservableCollection<TaskItemViewModel> PrivacyDebloatTasks { get; } = [];
    public ObservableCollection<TaskItemViewModel> LaptopPowerTasks { get; } = [];
    public ObservableCollection<PersonalConfigMapping> PersonalConfigs { get; } = [];
    public ObservableCollection<RunBackupSummary> BackupRuns { get; } = [];
    public ObservableCollection<string> Logs { get; } = [];

    private IEnumerable<TaskItemViewModel> AllTaskViewModels =>
        SystemTweakTasks.Concat(PrivacyDebloatTasks).Concat(LaptopPowerTasks);

    public string ActiveSection
    {
        get => _activeSection;
        set { _activeSection = value; OnPropertyChanged(); }
    }

    public bool IsLogDrawerOpen
    {
        get => _isLogDrawerOpen;
        set
        {
            _isLogDrawerOpen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LogToggleLabel));
        }
    }

    public string LogToggleLabel => IsLogDrawerOpen ? $"收起日志 ({Logs.Count})" : $"实时日志 ({Logs.Count})";

    public string SoftwareSearchText
    {
        get => _softwareSearchText;
        set
        {
            _softwareSearchText = value;
            OnPropertyChanged();
            ApplySoftwareFilter();
        }
    }

    public string TweakSearchText
    {
        get => _tweakSearchText;
        set
        {
            _tweakSearchText = value;
            OnPropertyChanged();
            ApplySystemTweakFilter();
        }
    }

    public bool OnlyPendingTweaks
    {
        get => _onlyPendingTweaks;
        set
        {
            _onlyPendingTweaks = value;
            OnPropertyChanged();
            ApplySystemTweakFilter();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotBusy));
            OnPropertyChanged(nameof(CanRetryFailed));
        }
    }

    public bool IsNotBusy => !_isBusy;
    public bool CanRetryFailed => !_isBusy && _lastFailedIds.Count > 0;
    public string RetryFailedLabel => _lastFailedIds.Count > 0 ? $"重试失败 ({_lastFailedIds.Count})" : "重试失败";

    // Dashboard KPI Properties
    public int SelectedSoftwareCount => SoftwareItems.Count(s => s.IsSelected);
    public int TotalSoftwareCount => SoftwareItems.Count;
    public int SelectedTaskCount => AllTaskViewModels.Count(t => t.IsSelected);
    public int TotalTaskCount => AllTaskViewModels.Count();
    public int AppliedTaskCount => AllTaskViewModels.Count(t => t.CheckStatus == TaskCheckStatus.Applied);
    public int QueuedTotalCount => SelectedSoftwareCount + SelectedTaskCount;
    public string ApplyPrimaryButtonText => QueuedTotalCount > 0 ? $"执行已勾选 ({QueuedTotalCount})" : "执行已勾选";
    public string SoftwareNavBadge => $"{SelectedSoftwareCount}/{TotalSoftwareCount}";
    public string SystemNavBadge => $"{SystemTweakTasks.Count(t => t.IsSelected)}/{SystemTweakTasks.Count}";
    public string PrivacyNavBadge => $"{PrivacyDebloatTasks.Count(t => t.IsSelected)}/{PrivacyDebloatTasks.Count}";
    public string LaptopNavBadge => $"{LaptopPowerTasks.Count(t => t.IsSelected)}/{LaptopPowerTasks.Count}";
    public bool HasBackupRuns => BackupRuns.Count > 0;

    public ProfileOption? SelectedProfileOption
    {
        get => _selectedProfileOption;
        set
        {
            if (_selectedProfileOption == value) return;
            _selectedProfileOption = value;
            OnPropertyChanged();
            if (value is not null && File.Exists(value.FilePath))
            {
                _ = LoadProfileAsync(value.FilePath);
            }
        }
    }

    public StrategyOption SelectedStrategy
    {
        get => _selectedStrategy;
        set
        {
            _selectedStrategy = value;
            _currentProfile.Settings.InstallStrategy = value.Value;
            _currentProfile.Settings.PreferLocalInstaller = value.Value == GlobalInstallStrategy.PreferLocal;
            OnPropertyChanged();
        }
    }

    public RunBackupSummary? SelectedBackupRun
    {
        get => _selectedBackupRun;
        set { _selectedBackupRun = value; OnPropertyChanged(); }
    }

    public string ProfileName => _currentProfile.Name;
    public string ProfileDescription => _currentProfile.Description;

    public string ProfilePath
    {
        get => _profilePath;
        set { _profilePath = value; OnPropertyChanged(); }
    }

    public bool CreateRestorePointBeforeApply
    {
        get => _currentProfile.Settings.CreateRestorePointBeforeApply;
        set { _currentProfile.Settings.CreateRestorePointBeforeApply = value; OnPropertyChanged(); }
    }

    public string LocalInstallerDirectory
    {
        get => _currentProfile.Settings.LocalInstallerDirectory;
        set { _currentProfile.Settings.LocalInstallerDirectory = value; OnPropertyChanged(); }
    }

    public string CustomInstallRoot
    {
        get => _currentProfile.Settings.CustomInstallRoot ?? string.Empty;
        set { _currentProfile.Settings.CustomInstallRoot = value; OnPropertyChanged(); }
    }

    public string BackupDirectory
    {
        get => _currentProfile.Backup.BackupDirectory;
        set { _currentProfile.Backup.BackupDirectory = value; OnPropertyChanged(); }
    }

    public bool BackupIncludeDrivers
    {
        get => _currentProfile.Backup.IncludeDrivers;
        set { _currentProfile.Backup.IncludeDrivers = value; OnPropertyChanged(); }
    }

    public bool BackupIncludeWifi
    {
        get => _currentProfile.Backup.IncludeWifiProfiles;
        set { _currentProfile.Backup.IncludeWifiProfiles = value; OnPropertyChanged(); }
    }

    public bool BackupIncludeEnv
    {
        get => _currentProfile.Backup.IncludeEnvironmentVariables;
        set { _currentProfile.Backup.IncludeEnvironmentVariables = value; OnPropertyChanged(); }
    }

    public bool BackupIncludeConfigs
    {
        get => _currentProfile.Backup.IncludePersonalConfigs;
        set { _currentProfile.Backup.IncludePersonalConfigs = value; OnPropertyChanged(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public async Task InitializeAsync()
    {
        RefreshProfileList();
        var defaultOption = AvailableProfiles.FirstOrDefault(p => p.FilePath.EndsWith("default.laptop.json", StringComparison.OrdinalIgnoreCase))
            ?? AvailableProfiles.FirstOrDefault();

        if (defaultOption is not null)
        {
            _selectedProfileOption = defaultOption;
            OnPropertyChanged(nameof(SelectedProfileOption));
            await LoadProfileAsync(defaultOption.FilePath);
        }
        else
        {
            _currentProfile = new SetupProfile { Name = "内置默认方案" };
            ReloadCollectionsFromProfile();
            await ScanTasksAsync();
        }

        await RefreshBackupRunsAsync();
    }

    public void RefreshProfileList()
    {
        AvailableProfiles.Clear();
        var profilesDir = Path.Combine(_baseDirectory, "profiles");
        if (!Directory.Exists(profilesDir)) return;

        foreach (var file in Directory.GetFiles(profilesDir, "*.json").OrderBy(f => f))
        {
            var label = Path.GetFileNameWithoutExtension(file) switch
            {
                "default.laptop" => "通用笔记本默认方案",
                "ultrabook.battery" => "轻薄本续航优先",
                "gaming.performance" => "游戏本性能释放",
                var other => other
            };
            AvailableProfiles.Add(new ProfileOption(label, file));
        }
    }

    public async Task LoadProfileAsync(string filePath)
    {
        IsBusy = true;
        try
        {
            _currentProfile = await ProfileLoader.LoadFromFileAsync(filePath);
            ProfilePath = filePath;
            AppendLog($"已加载配置方案：{_currentProfile.Name} ({filePath})");
            SyncProfileSettingsToProperties();
            ReloadCollectionsFromProfile();
            await ScanTasksCoreAsync();
        }
        catch (Exception ex)
        {
            AppendLog($"加载方案失败：{ex.Message}");
            StatusMessage = $"加载方案失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SaveProfileAsync(string targetPath)
    {
        SyncSelectionsToProfile();
        await ProfileLoader.SaveToFileAsync(_currentProfile, targetPath);
        ProfilePath = targetPath;
        AppendLog($"已保存配置方案到：{targetPath}");
        StatusMessage = $"方案已保存：{Path.GetFileName(targetPath)}";
        RefreshProfileList();
    }

    public void SetSoftwareSelectionAll(bool selected)
    {
        foreach (var item in FilteredSoftwareItems)
        {
            item.IsSelected = selected;
        }
    }

    public void SetTaskListSelection(IEnumerable<TaskItemViewModel> list, bool selected, bool onlyNotApplied = false)
    {
        foreach (var item in list)
        {
            if (onlyNotApplied)
            {
                item.IsSelected = item.CheckStatus == TaskCheckStatus.NotApplied;
            }
            else
            {
                item.IsSelected = selected;
            }
        }
    }

    public void AddPersonalConfigRow()
    {
        PersonalConfigs.Add(new PersonalConfigMapping
        {
            Name = "自定义配置项",
            SourcePath = @"%USERPROFILE%\path\to\config",
            IsDirectory = false,
            Enabled = true
        });
    }

    public void RemovePersonalConfigRow(PersonalConfigMapping item)
    {
        PersonalConfigs.Remove(item);
    }

    public async Task ScanTasksAsync()
    {
        IsBusy = true;
        try
        {
            await ScanTasksCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ScanTasksCoreAsync()
    {
        StatusMessage = "正在只读扫描当前系统优化项状态...";
        var ctx = CreateContext(dryRun: true);
        var report = await _services.Orchestrator.ScanAllAsync(_currentProfile, ctx);
        var map = report.ToDictionary(r => r.Metadata.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var vm in AllTaskViewModels)
        {
            if (map.TryGetValue(vm.Metadata.Id, out var scan))
            {
                vm.CheckStatus = scan.CheckResult.Status;
                vm.StatusText = scan.CheckResult.Summary;
                vm.DetailText = string.IsNullOrWhiteSpace(scan.CheckResult.CurrentValue)
                    ? scan.Metadata.Description
                    : $"{scan.Metadata.Description}\n当前：{scan.CheckResult.CurrentValue}  →  目标：{scan.CheckResult.DesiredValue}";
            }
        }

        ApplySystemTweakFilter();
        NotifySummaryCounters();
        StatusMessage = $"扫描完成：本机已生效 {AppliedTaskCount}/{TotalTaskCount} 项优化";
        AppendLog(StatusMessage);
    }

    public async Task ScanSoftwareAsync()
    {
        IsBusy = true;
        StatusMessage = "正在检测软件已安装状态...";
        try
        {
            SyncSelectionsToProfile();
            var ctx = CreateContext(dryRun: true);
            var report = await _services.Orchestrator.ScanSoftwareAsync(_currentProfile, ctx);
            var map = report.ToDictionary(r => r.Config.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var vm in SoftwareItems)
            {
                if (map.TryGetValue(vm.Config.Id, out var item))
                {
                    if (item.IsInstalled)
                    {
                        vm.StatusText = "已安装";
                        vm.StatusTone = "Success";
                    }
                    else if (item.HasLocalInstaller)
                    {
                        vm.StatusText = "本地包就绪";
                        vm.StatusTone = "Info";
                    }
                    else
                    {
                        vm.StatusText = "未安装";
                        vm.StatusTone = "Neutral";
                    }
                }
            }

            var installedCount = report.Count(r => r.IsInstalled);
            StatusMessage = $"软件状态检测完成：已安装 {installedCount}/{report.Count} 款";
            AppendLog(StatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void DiscoverLocalInstallers()
    {
        SyncSelectionsToProfile();
        var found = HybridSoftwareInstaller.DiscoverExtraLocalInstallers(_currentProfile, _baseDirectory);
        var added = 0;
        foreach (var item in found)
        {
            if (_currentProfile.Software.All(s => !s.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _currentProfile.Software.Add(item);
                SoftwareItems.Add(new SoftwareItemViewModel(item, NotifySummaryCounters)
                {
                    StatusText = "本地包就绪",
                    StatusTone = "Info"
                });
                added++;
            }
        }

        ApplySoftwareFilter();
        NotifySummaryCounters();
        StatusMessage = added > 0 ? $"从本地目录新发现 {added} 个离线安装包" : "本地目录中没有未配置的新安装包";
        AppendLog(StatusMessage);
    }

    public async Task CheckWingetAsync()
    {
        IsBusy = true;
        StatusMessage = "正在检测 Winget 环境并刷新源...";
        try
        {
            var report = await _services.WingetEnvironment.CheckAsync();
            AppendLog($"[Winget] {report.Summary}");
            if (report.IsAvailable)
            {
                var (_, updateMsg) = await _services.WingetEnvironment.InitializeSourcesAsync(dryRun: false);
                AppendLog($"[Winget] {updateMsg}");
                StatusMessage = $"{report.Summary} · {updateMsg}";
            }
            else
            {
                StatusMessage = report.Summary;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool SelectedTasksRequireAdmin() =>
        AllTaskViewModels.Any(t => t.IsSelected && t.Metadata.RequiresAdmin);

    public async Task RunSelectedAsync(bool dryRun, bool retryFailedOnly = false)
    {
        IsBusy = true;
        IsLogDrawerOpen = true;
        StatusMessage = dryRun ? "正在生成演练计划 (Dry-Run)..." : "正在执行已勾选的安装与优化项...";
        try
        {
            SyncSelectionsToProfile();
            var onlyIds = retryFailedOnly && _lastFailedIds.Count > 0
                ? _lastFailedIds.ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;

            var ctx = CreateContext(dryRun);
            var report = await _services.Orchestrator.ExecuteProfileAsync(_currentProfile, ctx, onlyIds);

            var succeeded = report.Results.Count(r => r.Outcome is ExecutionOutcome.Succeeded or ExecutionOutcome.DryRunPlanned);
            var skipped = report.Results.Count(r => r.Outcome == ExecutionOutcome.Skipped);
            var failed = report.FailedResults.Count;

            if (!dryRun)
            {
                _lastFailedIds = report.FailedResults.Select(f => f.TaskId).ToList();
                OnPropertyChanged(nameof(CanRetryFailed));
                OnPropertyChanged(nameof(RetryFailedLabel));
            }

            StatusMessage = dryRun
                ? $"演练完成：计划 {succeeded} 项，跳过 {skipped} 项，失败 {failed} 项"
                : $"执行完成（{report.RunId}）：成功 {succeeded} 项，跳过 {skipped} 项，失败 {failed} 项";

            if (!dryRun)
            {
                await ScanTasksCoreAsync();
                await RefreshBackupRunsAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task GenerateBatteryReportAsync()
    {
        IsBusy = true;
        StatusMessage = "正在生成电池健康报告...";
        try
        {
            var res = await _services.BatteryReport.GenerateAsync(Path.Combine(_baseDirectory, "logs"));
            AppendLog($"[电池报告] {res.Message}");
            StatusMessage = res.Message;
            if (res.Succeeded && File.Exists(res.OutputPath))
            {
                Process.Start(new ProcessStartInfo(res.OutputPath) { UseShellExecute = true });
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RunMigrationBackupAsync(bool isExport, bool dryRun)
    {
        IsBusy = true;
        IsLogDrawerOpen = true;
        StatusMessage = isExport
            ? (dryRun ? "正在演练预览重装前备份..." : "正在导出重装前备份...")
            : (dryRun ? "正在演练预览重装后恢复..." : "正在执行重装后恢复...");
        try
        {
            _currentProfile.Backup.PersonalConfigs = PersonalConfigs.ToList();
            var results = isExport
                ? await _services.MigrationBackup.ExportAllAsync(_currentProfile.Backup, _baseDirectory, dryRun, AppendLog)
                : await _services.MigrationBackup.RestoreAllAsync(_currentProfile.Backup, _baseDirectory, dryRun, AppendLog);

            var ok = results.Count(r => r.Succeeded);
            StatusMessage = $"{(isExport ? "备份导出" : "重装恢复")}{(dryRun ? "演练" : string.Empty)}完成：成功 {ok}/{results.Count} 项";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RefreshBackupRunsAsync()
    {
        var runs = await _services.BackupStore.ListRunsAsync();
        BackupRuns.Clear();
        foreach (var r in runs)
        {
            BackupRuns.Add(r);
        }

        SelectedBackupRun = BackupRuns.FirstOrDefault();
        OnPropertyChanged(nameof(HasBackupRuns));
    }

    public async Task RevertSelectedRunAsync(bool dryRun)
    {
        if (SelectedBackupRun is null) return;
        IsBusy = true;
        IsLogDrawerOpen = true;
        StatusMessage = dryRun ? "正在演练回滚..." : $"正在回滚批次 {SelectedBackupRun.RunId}...";
        try
        {
            var ctx = CreateContext(dryRun);
            var results = await _services.Orchestrator.RevertRunAsync(SelectedBackupRun.RunId, ctx);
            foreach (var r in results)
            {
                AppendLog($"[回滚:{r.Outcome}] {r.TaskName} -> {r.Message}");
            }

            StatusMessage = $"回滚{(dryRun ? "演练" : string.Empty)}完成：处理 {results.Count} 项";
            if (!dryRun)
            {
                await ScanTasksCoreAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void OpenDirectoryInExplorer(string subFolder)
    {
        var full = Path.Combine(_baseDirectory, subFolder);
        Directory.CreateDirectory(full);
        Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
    }

    public void RestartAsAdministrator()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
        System.Windows.Application.Current.Shutdown();
    }

    public void ClearLogs()
    {
        Logs.Clear();
        OnPropertyChanged(nameof(LogToggleLabel));
    }

    private void ApplySoftwareFilter()
    {
        FilteredSoftwareItems.Clear();
        var q = SoftwareSearchText.Trim();
        foreach (var item in SoftwareItems)
        {
            if (string.IsNullOrEmpty(q)
                || item.Config.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.Config.Category.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (item.Config.WingetId?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                FilteredSoftwareItems.Add(item);
            }
        }
    }

    private void ApplySystemTweakFilter()
    {
        FilteredSystemTweakTasks.Clear();
        var q = TweakSearchText.Trim();
        foreach (var item in SystemTweakTasks)
        {
            if (OnlyPendingTweaks && item.CheckStatus == TaskCheckStatus.Applied)
            {
                continue;
            }

            if (string.IsNullOrEmpty(q)
                || item.Metadata.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.Metadata.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.Metadata.Id.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredSystemTweakTasks.Add(item);
            }
        }
    }

    private void NotifySummaryCounters()
    {
        OnPropertyChanged(nameof(SelectedSoftwareCount));
        OnPropertyChanged(nameof(TotalSoftwareCount));
        OnPropertyChanged(nameof(SelectedTaskCount));
        OnPropertyChanged(nameof(TotalTaskCount));
        OnPropertyChanged(nameof(AppliedTaskCount));
        OnPropertyChanged(nameof(QueuedTotalCount));
        OnPropertyChanged(nameof(ApplyPrimaryButtonText));
        OnPropertyChanged(nameof(SoftwareNavBadge));
        OnPropertyChanged(nameof(SystemNavBadge));
        OnPropertyChanged(nameof(PrivacyNavBadge));
        OnPropertyChanged(nameof(LaptopNavBadge));
    }

    private void SyncProfileSettingsToProperties()
    {
        OnPropertyChanged(nameof(ProfileName));
        OnPropertyChanged(nameof(ProfileDescription));
        OnPropertyChanged(nameof(CreateRestorePointBeforeApply));
        OnPropertyChanged(nameof(LocalInstallerDirectory));
        OnPropertyChanged(nameof(CustomInstallRoot));
        OnPropertyChanged(nameof(BackupDirectory));
        OnPropertyChanged(nameof(BackupIncludeDrivers));
        OnPropertyChanged(nameof(BackupIncludeWifi));
        OnPropertyChanged(nameof(BackupIncludeEnv));
        OnPropertyChanged(nameof(BackupIncludeConfigs));

        _selectedStrategy = InstallStrategies.FirstOrDefault(s => s.Value == _currentProfile.Settings.InstallStrategy)
            ?? InstallStrategies[0];
        OnPropertyChanged(nameof(SelectedStrategy));
    }

    private void ReloadCollectionsFromProfile()
    {
        SystemTweakTasks.Clear();
        PrivacyDebloatTasks.Clear();
        LaptopPowerTasks.Clear();

        var enabledTasks = _currentProfile.Tasks.ToDictionary(t => t.Id, t => t.Enabled, StringComparer.OrdinalIgnoreCase);
        foreach (var task in _services.Orchestrator.RegisteredTasks.OrderBy(t => t.Metadata.Id))
        {
            var selected = enabledTasks.TryGetValue(task.Metadata.Id, out var isEnabled) && isEnabled;
            var vm = new TaskItemViewModel(task.Metadata, selected, NotifySummaryCounters);
            switch (task.Metadata.Category)
            {
                case TaskCategory.SystemTweak:
                    SystemTweakTasks.Add(vm);
                    break;
                case TaskCategory.PrivacyDebloat:
                    PrivacyDebloatTasks.Add(vm);
                    break;
                case TaskCategory.LaptopPower:
                    LaptopPowerTasks.Add(vm);
                    break;
            }
        }

        SoftwareItems.Clear();
        foreach (var sw in _currentProfile.Software)
        {
            SoftwareItems.Add(new SoftwareItemViewModel(sw, NotifySummaryCounters));
        }

        PersonalConfigs.Clear();
        foreach (var cfg in _currentProfile.Backup.PersonalConfigs)
        {
            PersonalConfigs.Add(cfg);
        }

        ApplySoftwareFilter();
        ApplySystemTweakFilter();
        NotifySummaryCounters();
    }

    private void SyncSelectionsToProfile()
    {
        var existingParams = _currentProfile.Tasks
            .ToDictionary(t => t.Id, t => t.Parameters, StringComparer.OrdinalIgnoreCase);

        _currentProfile.Tasks = AllTaskViewModels
            .Select(t => new TaskItemConfig
            {
                Id = t.Metadata.Id,
                Enabled = t.IsSelected,
                Parameters = existingParams.TryGetValue(t.Metadata.Id, out var p) ? p : null
            })
            .ToList();

        _currentProfile.Backup.PersonalConfigs = PersonalConfigs.ToList();
    }

    private TaskExecutionContext CreateContext(bool dryRun) => new(
        RunId: $"gui-{DateTimeOffset.Now:yyyyMMdd-HHmmss}",
        DryRun: dryRun,
        BaseDirectory: _baseDirectory,
        Settings: _currentProfile.Settings,
        Log: AppendLog);

    private void AppendLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        void Add()
        {
            Logs.Add(line);
            OnPropertyChanged(nameof(LogToggleLabel));
        }

        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(Add);
        }
        else
        {
            Add();
        }
    }

    private static string ResolveWorkspaceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "profiles")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        return Environment.CurrentDirectory;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

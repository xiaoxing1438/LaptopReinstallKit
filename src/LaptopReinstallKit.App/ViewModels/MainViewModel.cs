using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Services;
using LaptopReinstallKit.Modules;

namespace LaptopReinstallKit.App.ViewModels;

public sealed class TaskItemViewModel : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _statusText = "待扫描";
    private string _detailText = string.Empty;

    public TaskItemViewModel(TaskMetadata metadata, bool isSelected)
    {
        Metadata = metadata;
        _isSelected = isSelected;
    }

    public TaskMetadata Metadata { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; OnPropertyChanged(); }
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

    public string CategoryDisplay => Metadata.Category switch
    {
        TaskCategory.Software => "软件装机",
        TaskCategory.SystemTweak => "系统优化",
        TaskCategory.PrivacyDebloat => "隐私精简",
        TaskCategory.LaptopPower => "笔记本电源",
        TaskCategory.BackupRestore => "备份恢复",
        _ => Metadata.Category.ToString()
    };

    public string RiskDisplay => Metadata.RiskLevel switch
    {
        RiskLevel.Safe => "安全",
        RiskLevel.Moderate => "中等",
        RiskLevel.Advanced => "高级",
        _ => Metadata.RiskLevel.ToString()
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class SoftwareItemViewModel : INotifyPropertyChanged
{
    private bool _isSelected;

    public SoftwareItemViewModel(SoftwareItemConfig config)
    {
        Config = config;
        _isSelected = config.Enabled;
    }

    public SoftwareItemConfig Config { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            _isSelected = value;
            Config.Enabled = value;
            OnPropertyChanged();
        }
    }

    public string SourceDisplay => Config.Source switch
    {
        SoftwareSourceMode.Hybrid => "混合 (Winget + 本地)",
        SoftwareSourceMode.Winget => "仅 Winget",
        SoftwareSourceMode.Local => "仅本地离线",
        _ => Config.Source.ToString()
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly string _baseDirectory;
    private readonly TaskOrchestrator _orchestrator;
    private SetupProfile _currentProfile = new();
    private bool _isBusy;
    private string _profilePath = string.Empty;
    private string _statusMessage = "就绪 — 可先点击“扫描当前状态”安全检测本机状态。";

    public MainViewModel()
    {
        _baseDirectory = ResolveWorkspaceRoot();
        _orchestrator = ModuleRegistry.CreateDefaultOrchestrator(_baseDirectory);
        _profilePath = Path.Combine(_baseDirectory, "profiles", "default.laptop.json");
    }

    public ObservableCollection<TaskItemViewModel> Tasks { get; } = [];
    public ObservableCollection<SoftwareItemViewModel> SoftwareItems { get; } = [];
    public ObservableCollection<string> Logs { get; } = [];

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotBusy));
        }
    }

    public bool IsNotBusy => !_isBusy;

    public string ProfileName => _currentProfile.Name;

    public string ProfilePath
    {
        get => _profilePath;
        set { _profilePath = value; OnPropertyChanged(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public async Task InitializeAsync()
    {
        if (File.Exists(ProfilePath))
        {
            _currentProfile = await ProfileLoader.LoadFromFileAsync(ProfilePath);
            AppendLog($"已加载方案：{_currentProfile.Name} ({ProfilePath})");
        }
        else
        {
            _currentProfile = new SetupProfile { Name = "内置默认方案" };
            AppendLog("未找到默认方案文件，已使用内置空方案。");
        }

        OnPropertyChanged(nameof(ProfileName));
        ReloadCollectionsFromProfile();
        await ScanAsync();
    }

    public async Task ScanAsync()
    {
        IsBusy = true;
        StatusMessage = "正在只读扫描当前系统状态...";
        try
        {
            var ctx = CreateContext(dryRun: true);
            var report = await _orchestrator.ScanAllAsync(_currentProfile, ctx);
            var map = report.ToDictionary(r => r.Metadata.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var vm in Tasks)
            {
                if (map.TryGetValue(vm.Metadata.Id, out var scan))
                {
                    vm.StatusText = scan.CheckResult.Summary;
                    vm.DetailText = string.IsNullOrWhiteSpace(scan.CheckResult.CurrentValue)
                        ? scan.Metadata.Description
                        : $"当前：{scan.CheckResult.CurrentValue} | 目标：{scan.CheckResult.DesiredValue}";
                }
            }

            StatusMessage = $"扫描完成（共 {Tasks.Count} 项优化任务，{SoftwareItems.Count} 项软件配置）";
            AppendLog(StatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RunSelectedAsync(bool dryRun)
    {
        IsBusy = true;
        StatusMessage = dryRun ? "正在生成演练计划 (Dry-Run)..." : "正在执行已勾选项目...";
        try
        {
            SyncSelectionsToProfile();
            var ctx = CreateContext(dryRun);
            var report = await _orchestrator.ExecuteProfileAsync(_currentProfile, ctx);

            var succeeded = report.Results.Count(r => r.Outcome is ExecutionOutcome.Succeeded or ExecutionOutcome.DryRunPlanned);
            var skipped = report.Results.Count(r => r.Outcome == ExecutionOutcome.Skipped);
            var failed = report.Results.Count(r => r.Outcome == ExecutionOutcome.Failed);

            StatusMessage = dryRun
                ? $"演练完成：计划执行 {succeeded} 项，跳过 {skipped} 项，失败 {failed} 项"
                : $"执行完成（RunId={report.RunId}）：成功 {succeeded} 项，跳过 {skipped} 项，失败 {failed} 项";

            if (!dryRun)
            {
                await ScanAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ReloadCollectionsFromProfile()
    {
        Tasks.Clear();
        var enabledTasks = _currentProfile.Tasks.ToDictionary(t => t.Id, t => t.Enabled, StringComparer.OrdinalIgnoreCase);
        foreach (var task in _orchestrator.RegisteredTasks.OrderBy(t => t.Metadata.Category).ThenBy(t => t.Metadata.Id))
        {
            var selected = enabledTasks.TryGetValue(task.Metadata.Id, out var isEnabled) && isEnabled;
            Tasks.Add(new TaskItemViewModel(task.Metadata, selected));
        }

        SoftwareItems.Clear();
        foreach (var sw in _currentProfile.Software)
        {
            SoftwareItems.Add(new SoftwareItemViewModel(sw));
        }
    }

    private void SyncSelectionsToProfile()
    {
        _currentProfile.Tasks = Tasks
            .Select(t => new TaskItemConfig { Id = t.Metadata.Id, Enabled = t.IsSelected })
            .ToList();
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
        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => Logs.Add(line));
        }
        else
        {
            Logs.Add(line);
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

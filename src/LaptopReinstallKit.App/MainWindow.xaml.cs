using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LaptopReinstallKit.App.ViewModels;
using LaptopReinstallKit.Core.Models;
using Microsoft.Win32;

namespace LaptopReinstallKit.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
    }

    private void OnJumpSoftware(object sender, MouseButtonEventArgs e) => _viewModel.ActiveSection = "Software";
    private void OnJumpSystem(object sender, MouseButtonEventArgs e) => _viewModel.ActiveSection = "SystemTweaks";
    private void OnJumpLaptop(object sender, MouseButtonEventArgs e) => _viewModel.ActiveSection = "LaptopPower";
    private void OnJumpBackup(object sender, MouseButtonEventArgs e) => _viewModel.ActiveSection = "BackupRestore";

    private void OnToggleLogDrawerClick(object sender, RoutedEventArgs e) =>
        _viewModel.IsLogDrawerOpen = !_viewModel.IsLogDrawerOpen;

    private void OnSelectAllSoftwareClick(object sender, RoutedEventArgs e) => _viewModel.SetSoftwareSelectionAll(true);
    private void OnUnselectAllSoftwareClick(object sender, RoutedEventArgs e) => _viewModel.SetSoftwareSelectionAll(false);

    private void OnSelectAllSystemClick(object sender, RoutedEventArgs e) =>
        _viewModel.SetTaskListSelection(_viewModel.FilteredSystemTweakTasks, selected: true);

    private void OnSelectPendingSystemClick(object sender, RoutedEventArgs e) =>
        _viewModel.SetTaskListSelection(_viewModel.FilteredSystemTweakTasks, selected: true, onlyNotApplied: true);

    private void OnUnselectAllSystemClick(object sender, RoutedEventArgs e) =>
        _viewModel.SetTaskListSelection(_viewModel.FilteredSystemTweakTasks, selected: false);

    private void OnAddPersonalConfigClick(object sender, RoutedEventArgs e) => _viewModel.AddPersonalConfigRow();

    private void OnRemovePersonalConfigClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PersonalConfigMapping item })
        {
            _viewModel.RemovePersonalConfigRow(item);
        }
    }

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.ScanTasksAsync();
    }

    private async void OnScanSoftwareClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.ScanSoftwareAsync();
    }

    private void OnDiscoverLocalClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        _viewModel.DiscoverLocalInstallers();
    }

    private async void OnCheckWingetClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.CheckWingetAsync();
    }

    private async void OnDryRunClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.RunSelectedAsync(dryRun: true);
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;

        if (_viewModel.SelectedTasksRequireAdmin() && !_viewModel.IsAdmin)
        {
            var elevate = MessageBox.Show(
                "已勾选项目中包含需要管理员权限的系统优化项（如遥测策略、关闭休眠、现代待机等）。\n是否立即以管理员身份重启本程序？\n（选择“否”则继续以当前权限执行，无权限项会自动提示失败）",
                "需要管理员权限",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);

            if (elevate == MessageBoxResult.Cancel) return;
            if (elevate == MessageBoxResult.Yes)
            {
                _viewModel.RestartAsAdministrator();
                return;
            }
        }

        var confirm = MessageBox.Show(
            $"确定要执行已勾选的 {_viewModel.QueuedTotalCount} 项安装与优化任务吗？\n执行前会自动记录可回滚项的原始值快照，并写入审计日志。",
            "确认执行",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;
        await _viewModel.RunSelectedAsync(dryRun: false);
    }

    private async void OnRetryFailedClick(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanRetryFailed) return;
        await _viewModel.RunSelectedAsync(dryRun: false, retryFailedOnly: true);
    }

    private async void OnImportProfileClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入 JSON 配置方案",
            Filter = "JSON 方案文件 (*.json)|*.json|所有文件 (*.*)|*.*",
            InitialDirectory = Path.Combine(_viewModel.BaseDirectory, "profiles")
        };

        if (dialog.ShowDialog() == true)
        {
            await _viewModel.LoadProfileAsync(dialog.FileName);
        }
    }

    private async void OnExportProfileClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "保存/导出 JSON 配置方案",
            Filter = "JSON 方案文件 (*.json)|*.json",
            FileName = Path.GetFileName(_viewModel.ProfilePath) is { Length: > 0 } name ? name : "custom.laptop.json",
            InitialDirectory = Path.Combine(_viewModel.BaseDirectory, "profiles")
        };

        if (dialog.ShowDialog() == true)
        {
            await _viewModel.SaveProfileAsync(dialog.FileName);
        }
    }

    private async void OnBatteryReportClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.GenerateBatteryReportAsync();
    }

    private async void OnBackupExportDryRunClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.RunMigrationBackupAsync(isExport: true, dryRun: true);
    }

    private async void OnBackupExportClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.RunMigrationBackupAsync(isExport: true, dryRun: false);
    }

    private async void OnBackupRestoreDryRunClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.RunMigrationBackupAsync(isExport: false, dryRun: true);
    }

    private async void OnBackupRestoreClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        var confirm = MessageBox.Show(
            "确定要从备份目录恢复选中的驱动、Wi-Fi、环境变量与个人配置吗？\n（环境变量采用智能合并去重，个人配置文件覆盖前会自动保留 .bak 备份）",
            "确认恢复",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;
        await _viewModel.RunMigrationBackupAsync(isExport: false, dryRun: false);
    }

    private async void OnRefreshRunsClick(object sender, RoutedEventArgs e) => await _viewModel.RefreshBackupRunsAsync();

    private async void OnRevertDryRunClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.RevertSelectedRunAsync(dryRun: true);
    }

    private async void OnRevertClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy || _viewModel.SelectedBackupRun is null) return;
        var confirm = MessageBox.Show(
            $"确定要回滚批次 {_viewModel.SelectedBackupRun.RunId} 中的所有可回滚修改吗？",
            "确认回滚",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;
        await _viewModel.RevertSelectedRunAsync(dryRun: false);
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e) => _viewModel.OpenDirectoryInExplorer("logs");
    private void OnOpenBackupsClick(object sender, RoutedEventArgs e) => _viewModel.OpenDirectoryInExplorer("backups");

    private void OnRestartAdminClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsAdmin) return;
        _viewModel.RestartAsAdministrator();
    }

    private void OnClearLogsClick(object sender, RoutedEventArgs e) => _viewModel.ClearLogs();
}

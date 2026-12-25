using System.Windows;
using LaptopReinstallKit.App.ViewModels;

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

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.ScanAsync();
    }

    private async void OnDryRunClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        await _viewModel.RunSelectedAsync(dryRun: true);
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        var confirm = MessageBox.Show(
            "确定要对当前系统执行已勾选的安装与优化项目吗？\n执行前会自动记录可回滚项的原始值快照。",
            "确认执行",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.RunSelectedAsync(dryRun: false);
    }
}

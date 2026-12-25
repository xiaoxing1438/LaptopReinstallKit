using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Modules.PrivacyDebloat;

/// <summary>
/// Safely removes explicitly whitelisted preinstalled UWP bloatware apps while hard-blocking removal of Windows Store and core components.
/// </summary>
public sealed class RemoveBloatwareAppsTask : ISetupTask
{
    public static readonly IReadOnlyList<string> DefaultRemovablePackages =
    [
        "Clipchamp.Clipchamp",
        "Microsoft.BingNews",
        "Microsoft.BingWeather",
        "Microsoft.MicrosoftSolitaireCollection",
        "Microsoft.WindowsFeedbackHub",
        "Microsoft.Todos",
        "Microsoft.GetHelp",
        "Microsoft.Getstarted",
        "Microsoft.PowerAutomateDesktop"
    ];

    public static readonly IReadOnlySet<string> ProtectedCorePrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsStore",
        "Microsoft.DesktopAppInstaller",
        "Microsoft.WindowsTerminal",
        "Microsoft.StorePurchaseApp",
        "Microsoft.VCLibs",
        "Microsoft.UI.Xaml",
        "Microsoft.NET",
        "Microsoft.HEVCVideoExtension",
        "Microsoft.WebpImageExtension",
        "Microsoft.Windows.Photos",
        "Microsoft.WindowsCalculator",
        "Microsoft.WindowsNotepad",
        "Microsoft.ScreenSketch"
    };

    private readonly IProcessRunner _processRunner;

    public RemoveBloatwareAppsTask(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "debloat.remove-bloatware-apps",
        Name: "卸载自带冗余预装应用（安全白名单）",
        Description: "仅清理新闻、天气、纸牌、Clipchamp、反馈中心等冗余 UWP 应用；硬编码保护应用商店、Winget、终端、计算器与核心运行库，绝不误删。",
        Category: TaskCategory.PrivacyDebloat,
        RiskLevel: RiskLevel.Moderate,
        RequiresAdmin: false,
        RequiresReboot: false,
        SupportsRevert: false);

    public static IReadOnlyList<string> ResolveSafeTargetList(IReadOnlyDictionary<string, string>? parameters)
    {
        IEnumerable<string> requested = DefaultRemovablePackages;
        if (parameters is not null
            && parameters.TryGetValue("packages", out var customRaw)
            && !string.IsNullOrWhiteSpace(customRaw))
        {
            requested = customRaw
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        return requested
            .Where(pkg => !IsProtectedPackage(pkg))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsProtectedPackage(string packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName))
        {
            return true;
        }

        return ProtectedCorePrefixes.Any(prefix =>
            packageName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || packageName.Contains("Store", StringComparison.OrdinalIgnoreCase)
            || packageName.Contains("AppInstaller", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var targets = ResolveSafeTargetList(context.Parameters);
        var installed = await QueryInstalledMatchingAsync(targets, cancellationToken);

        return installed.Count == 0
            ? new TaskCheckResult(TaskCheckStatus.Applied, "白名单中的冗余应用已全部清理", "0 个残留", "0 个残留")
            : new TaskCheckResult(
                TaskCheckStatus.NotApplied,
                $"检测到 {installed.Count} 个可清理的冗余预装应用",
                string.Join(", ", installed),
                "0 个残留");
    }

    public Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult<TaskBackupSnapshot?>(null);

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var targets = ResolveSafeTargetList(context.Parameters);
        var installed = await QueryInstalledMatchingAsync(targets, cancellationToken);
        if (installed.Count == 0)
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Skipped, "未检测到白名单中的冗余应用");
        }

        if (context.DryRun)
        {
            foreach (var pkg in installed)
            {
                context.WriteLog($"[Dry-Run] Get-AppxPackage -Name '{pkg}' | Remove-AppxPackage");
            }

            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, $"演练计划：卸载 {installed.Count} 个冗余应用");
        }

        var removed = 0;
        foreach (var pkg in installed)
        {
            if (IsProtectedPackage(pkg))
            {
                context.WriteLog($"[安全保护] 跳过受保护核心组件：{pkg}");
                continue;
            }

            var res = await _processRunner.RunAsync(
                "powershell.exe",
                $"-NoProfile -NonInteractive -Command \"Get-AppxPackage -Name '{pkg}' | Remove-AppxPackage -ErrorAction SilentlyContinue\"",
                cancellationToken: cancellationToken);

            if (res.IsSuccess)
            {
                removed++;
                context.WriteLog($"已卸载冗余应用：{pkg}");
            }
            else
            {
                context.WriteLog($"卸载 {pkg} 失败：{res.StandardError.Trim()}");
            }
        }

        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            removed > 0 ? ExecutionOutcome.Succeeded : ExecutionOutcome.Failed,
            $"已清理 {removed}/{installed.Count} 个冗余预装应用（随时可在 Microsoft Store 重装）");
    }

    public Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            ExecutionOutcome.Skipped,
            "UWP 应用卸载不支持自动回滚，可在 Microsoft Store 随时重新下载"));

    private async Task<List<string>> QueryInstalledMatchingAsync(
        IReadOnlyList<string> targets,
        CancellationToken cancellationToken)
    {
        var res = await _processRunner.RunAsync(
            "powershell.exe",
            "-NoProfile -NonInteractive -Command \"(Get-AppxPackage).Name\"",
            cancellationToken: cancellationToken);

        if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StandardOutput))
        {
            return [];
        }

        var installedSet = res.StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return targets.Where(t => installedSet.Contains(t)).ToList();
    }
}

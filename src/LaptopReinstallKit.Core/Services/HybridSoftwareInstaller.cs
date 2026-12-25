using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Core.Services;

public sealed class HybridSoftwareInstaller
{
    private readonly ISoftwareProvider _wingetProvider;
    private readonly ISoftwareProvider _localProvider;

    public HybridSoftwareInstaller(ISoftwareProvider wingetProvider, ISoftwareProvider localProvider)
    {
        _wingetProvider = wingetProvider;
        _localProvider = localProvider;
    }

    public async Task<IReadOnlyList<ISoftwareProvider>> ResolveOrderedProvidersAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var candidates = item.Source switch
        {
            SoftwareSourceMode.Winget => new[] { _wingetProvider },
            SoftwareSourceMode.Local => new[] { _localProvider },
            SoftwareSourceMode.Hybrid => context.Settings.PreferLocalInstaller
                ? new[] { _localProvider, _wingetProvider }
                : new[] { _wingetProvider, _localProvider },
            _ => new[] { _wingetProvider, _localProvider }
        };

        var available = new List<ISoftwareProvider>();
        foreach (var provider in candidates)
        {
            if (await provider.CanHandleAsync(item, context, cancellationToken))
            {
                available.Add(provider);
            }
        }

        return available;
    }

    public async Task<bool> IsInstalledAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        if (await _wingetProvider.CanHandleAsync(item, context, cancellationToken)
            && await _wingetProvider.IsInstalledAsync(item, context, cancellationToken))
        {
            return true;
        }

        if (await _localProvider.CanHandleAsync(item, context, cancellationToken)
            && await _localProvider.IsInstalledAsync(item, context, cancellationToken))
        {
            return true;
        }

        return false;
    }

    public async Task<TaskExecutionResult> InstallAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        if (await IsInstalledAsync(item, context, cancellationToken))
        {
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.Skipped,
                "检测到已安装，自动跳过");
        }

        var providers = await ResolveOrderedProvidersAsync(item, context, cancellationToken);
        if (providers.Count == 0)
        {
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.Failed,
                "未找到可用的安装源（请检查 Winget ID 或本地安装包路径）");
        }

        TaskExecutionResult? lastFailure = null;
        foreach (var provider in providers)
        {
            context.WriteLog($"[{item.Name}] 尝试使用安装源: {provider.ProviderName}");
            var result = await provider.InstallAsync(item, context, cancellationToken);
            if (result.Outcome is ExecutionOutcome.Succeeded or ExecutionOutcome.DryRunPlanned or ExecutionOutcome.Skipped)
            {
                return result;
            }

            lastFailure = result;
            context.WriteLog($"[{item.Name}] 安装源 {provider.ProviderName} 失败：{result.Message}，尝试下一个备用源...");
        }

        return lastFailure ?? new TaskExecutionResult(
            $"software.{item.Id}",
            item.Name,
            ExecutionOutcome.Failed,
            "所有安装源均失败");
    }
}

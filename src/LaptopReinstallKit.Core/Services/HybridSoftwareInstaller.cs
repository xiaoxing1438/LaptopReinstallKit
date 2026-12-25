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
        var strategy = context.Settings.PreferLocalInstaller && context.Settings.InstallStrategy == GlobalInstallStrategy.PreferWinget
            ? GlobalInstallStrategy.PreferLocal
            : context.Settings.InstallStrategy;

        ISoftwareProvider[] candidates = strategy switch
        {
            GlobalInstallStrategy.LocalOnly => [_localProvider],
            _ => item.Source switch
            {
                SoftwareSourceMode.Winget => [_wingetProvider],
                SoftwareSourceMode.Local => [_localProvider],
                SoftwareSourceMode.Hybrid => strategy == GlobalInstallStrategy.PreferLocal
                    ? [_localProvider, _wingetProvider]
                    : [_wingetProvider, _localProvider],
                _ => [_wingetProvider, _localProvider]
            }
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
                "未找到可用的安装源（请检查 Winget ID、网络或本地安装包路径）");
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

    public static IReadOnlyList<SoftwareItemConfig> DiscoverExtraLocalInstallers(
        SetupProfile profile,
        string baseDirectory)
    {
        var dir = Path.IsPathRooted(profile.Settings.LocalInstallerDirectory)
            ? profile.Settings.LocalInstallerDirectory
            : Path.GetFullPath(Path.Combine(baseDirectory, profile.Settings.LocalInstallerDirectory));

        if (!Directory.Exists(dir))
        {
            return [];
        }

        var configuredFiles = profile.Software
            .Where(s => !string.IsNullOrWhiteSpace(s.LocalInstaller?.FileName))
            .Select(s => s.LocalInstaller!.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var discovered = new List<SoftwareItemConfig>();
        foreach (var file in Directory.GetFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
        {
            var ext = Path.GetExtension(file);
            if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".msi", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = Path.GetFileName(file);
            if (configuredFiles.Contains(fileName))
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(file);
            discovered.Add(new SoftwareItemConfig
            {
                Id = $"local.{stem}",
                Name = $"{stem} (本地发现)",
                Category = "本地离线包",
                Enabled = false,
                Source = SoftwareSourceMode.Local,
                LocalInstaller = new LocalInstallerConfig
                {
                    FileName = fileName,
                    SilentArgs = ext.Equals(".msi", StringComparison.OrdinalIgnoreCase) ? "/qn /norestart" : "/S"
                }
            });
        }

        return discovered;
    }
}

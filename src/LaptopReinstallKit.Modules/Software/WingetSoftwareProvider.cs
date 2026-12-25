using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Modules.Software;

public sealed class WingetSoftwareProvider : ISoftwareProvider
{
    private readonly IProcessRunner _processRunner;

    public WingetSoftwareProvider(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public string ProviderName => "Winget";

    public Task<bool> CanHandleAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(!string.IsNullOrWhiteSpace(item.WingetId));
    }

    public async Task<bool> IsInstalledAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(item.WingetId))
        {
            return false;
        }

        try
        {
            var result = await _processRunner.RunAsync(
                "winget",
                $"list --id \"{item.WingetId}\" -e --accept-source-agreements",
                cancellationToken: cancellationToken);

            return result.IsSuccess
                && result.StandardOutput.Contains(item.WingetId, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public async Task<TaskExecutionResult> InstallAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(item.WingetId))
        {
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.Failed,
                "未配置 WingetId");
        }

        var locationArg = BuildLocationArg(item, context);
        var args = $"install --id \"{item.WingetId}\" -e --silent --accept-package-agreements --accept-source-agreements{locationArg}";
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] winget {args}");
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.DryRunPlanned,
                $"演练计划：通过 Winget 安装 {item.WingetId}");
        }

        var result = await _processRunner.RunAsync("winget", args, cancellationToken: cancellationToken);
        if (result.IsSuccess)
        {
            context.WriteLog($"[Winget] 已成功安装 {item.Name} ({item.WingetId})");
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.Succeeded,
                $"通过 Winget 安装成功 ({item.WingetId})");
        }

        var errorText = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
        return new TaskExecutionResult(
            $"software.{item.Id}",
            item.Name,
            ExecutionOutcome.Failed,
            $"Winget 安装失败 (ExitCode={result.ExitCode}): {errorText.Trim()}");
    }

    public static string BuildLocationArg(SoftwareItemConfig item, TaskExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(context.Settings.CustomInstallRoot))
        {
            return string.Empty;
        }

        var folderName = string.IsNullOrWhiteSpace(item.CustomInstallSubFolder)
            ? SanitizeFolderName(item.Id)
            : item.CustomInstallSubFolder;

        var target = Path.Combine(context.Settings.CustomInstallRoot.Trim(), folderName);
        return $" --location \"{target}\"";
    }

    private static string SanitizeFolderName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}

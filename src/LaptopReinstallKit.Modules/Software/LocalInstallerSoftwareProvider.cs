using System.Security.Cryptography;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Modules.Software;

public sealed class LocalInstallerSoftwareProvider : ISoftwareProvider
{
    private readonly IProcessRunner _processRunner;

    public LocalInstallerSoftwareProvider(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public string ProviderName => "LocalInstaller";

    public Task<bool> CanHandleAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveInstallerPath(item, context);
        return Task.FromResult(fullPath is not null && File.Exists(fullPath));
    }

    public Task<bool> IsInstalledAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(false);
    }

    public async Task<TaskExecutionResult> InstallAsync(
        SoftwareItemConfig item,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveInstallerPath(item, context);
        if (fullPath is null || !File.Exists(fullPath))
        {
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.Failed,
                "未找到本地离线安装包文件");
        }

        var cfg = item.LocalInstaller!;
        if (!string.IsNullOrWhiteSpace(cfg.ExpectedSha256))
        {
            var actualHash = await ComputeSha256Async(fullPath, cancellationToken);
            if (!string.Equals(actualHash, cfg.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                return new TaskExecutionResult(
                    $"software.{item.Id}",
                    item.Name,
                    ExecutionOutcome.Failed,
                    $"本地安装包 SHA-256 校验失败（期望 {cfg.ExpectedSha256}，实际 {actualHash}）");
            }
        }

        var installDir = string.IsNullOrWhiteSpace(context.Settings.CustomInstallRoot)
            ? string.Empty
            : Path.Combine(context.Settings.CustomInstallRoot.Trim(), item.CustomInstallSubFolder ?? item.Id);

        var expandedArgs = (cfg.SilentArgs ?? string.Empty).Replace("{installDir}", installDir, StringComparison.OrdinalIgnoreCase);

        var isMsi = fullPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        var fileName = isMsi ? "msiexec.exe" : fullPath;
        var args = isMsi
            ? $"/i \"{fullPath}\" {(string.IsNullOrWhiteSpace(expandedArgs) ? "/qn /norestart" : expandedArgs)}"
            : expandedArgs;

        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] 本地静默安装: \"{fileName}\" {args}");
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.DryRunPlanned,
                $"演练计划：本地安装 {Path.GetFileName(fullPath)}");
        }

        var result = await _processRunner.RunAsync(fileName, args, Path.GetDirectoryName(fullPath), cancellationToken);
        if (result.IsSuccess || result.ExitCode == 3010)
        {
            context.WriteLog($"[Local] 已成功安装 {item.Name} (ExitCode={result.ExitCode})");
            return new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                ExecutionOutcome.Succeeded,
                result.ExitCode == 3010 ? "本地静默安装成功（需要重启生效）" : "本地静默安装成功");
        }

        return new TaskExecutionResult(
            $"software.{item.Id}",
            item.Name,
            ExecutionOutcome.Failed,
            $"本地安装失败 (ExitCode={result.ExitCode}): {result.StandardError.Trim()}");
    }

    private static string? ResolveInstallerPath(SoftwareItemConfig item, TaskExecutionContext context)
    {
        if (item.LocalInstaller is null || string.IsNullOrWhiteSpace(item.LocalInstaller.FileName))
        {
            return null;
        }

        var dir = Path.IsPathRooted(context.Settings.LocalInstallerDirectory)
            ? context.Settings.LocalInstallerDirectory
            : Path.GetFullPath(Path.Combine(context.BaseDirectory, context.Settings.LocalInstallerDirectory));

        return Path.Combine(dir, item.LocalInstaller.FileName);
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}

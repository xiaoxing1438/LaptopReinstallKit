using System.Security.Principal;
using LaptopReinstallKit.Core.Abstractions;

namespace LaptopReinstallKit.Modules.Infrastructure;

public sealed class WindowsSystemRestorePointService : ISystemRestorePointService
{
    private readonly IProcessRunner _processRunner;

    public WindowsSystemRestorePointService(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public static bool IsRunningAsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public async Task<(bool Succeeded, string Message)> TryCreateRestorePointAsync(
        string description,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        var safeDesc = description.Replace("'", "''");
        if (dryRun)
        {
            return (true, $"[Dry-Run] 将创建系统还原点：{description}");
        }

        if (!IsRunningAsAdministrator())
        {
            return (false, "当前非管理员权限，跳过创建系统还原点（建议以管理员身份运行以开启系统还原点保护）");
        }

        var psCmd = $"Checkpoint-Computer -Description '{safeDesc}' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop";
        var result = await _processRunner.RunAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{psCmd}\"",
            cancellationToken: cancellationToken);

        if (result.IsSuccess)
        {
            return (true, $"已成功创建系统还原点：{description}");
        }

        var err = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
        return (false, $"未能创建还原点（可能是系统保护未开启或 24 小时频率限制）：{err.Trim()}");
    }
}

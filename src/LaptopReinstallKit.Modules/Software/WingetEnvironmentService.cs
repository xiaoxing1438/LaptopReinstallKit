using LaptopReinstallKit.Core.Abstractions;

namespace LaptopReinstallKit.Modules.Software;

public sealed record WingetStatusReport(bool IsAvailable, string Version, string Summary);

public sealed class WingetEnvironmentService
{
    private readonly IProcessRunner _processRunner;

    public WingetEnvironmentService(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<WingetStatusReport> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var versionRes = await _processRunner.RunAsync("winget", "--version", cancellationToken: cancellationToken);
            if (!versionRes.IsSuccess)
            {
                return new WingetStatusReport(false, string.Empty, $"Winget 不可用：{versionRes.StandardError.Trim()}");
            }

            var ver = versionRes.StandardOutput.Trim();
            return new WingetStatusReport(true, ver, $"Winget 就绪（版本 {ver}）");
        }
        catch (Exception ex)
        {
            return new WingetStatusReport(false, string.Empty, $"未检测到 Winget：{ex.Message}");
        }
    }

    public async Task<(bool Succeeded, string Message)> InitializeSourcesAsync(
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        if (dryRun)
        {
            return (true, "[Dry-Run] 将执行 winget source update --accept-source-agreements");
        }

        var res = await _processRunner.RunAsync(
            "winget",
            "source update --accept-source-agreements",
            cancellationToken: cancellationToken);

        return res.IsSuccess
            ? (true, "Winget 软件源已更新就绪")
            : (false, $"Winget 源更新失败 (ExitCode={res.ExitCode})：{res.StandardError.Trim()}");
    }
}

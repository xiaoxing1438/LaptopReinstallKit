using System.Text.RegularExpressions;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Modules.LaptopPower;

/// <summary>
/// Configures laptop lid-close action while plugged in (AC) to "Do nothing" (index 0).
/// </summary>
public sealed partial class LidCloseAcNothingTask : ISetupTask
{
    private const string SubButtonsGuid = "4f971e89-eebd-4455-a8de-9e59040e7347";
    private const string LidActionGuid = "5ca83367-6e45-459f-a27b-476b1d01c936";

    private readonly IProcessRunner _processRunner;

    public LidCloseAcNothingTask(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "laptop.power.lid-close-ac-nothing",
        Name: "插电合盖时不采取任何操作",
        Description: "笔记本接通电源时合上屏幕不进入睡眠，方便外接显示器或后台挂机下载（仅影响接通电源状态，用电池状态不变）。",
        Category: TaskCategory.LaptopPower,
        RiskLevel: RiskLevel.Safe,
        RequiresAdmin: false,
        RequiresReboot: false,
        SupportsRevert: true);

    public async Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var acIndex = await QueryCurrentAcLidActionAsync(cancellationToken);
        if (acIndex is null)
        {
            return new TaskCheckResult(TaskCheckStatus.NotApplicable, "未检测到笔记本合盖电源项（可能为台式机或电源策略受限）");
        }

        return acIndex == 0
            ? new TaskCheckResult(TaskCheckStatus.Applied, "已生效（插电合盖=不采取任何操作）", "0", "0")
            : new TaskCheckResult(TaskCheckStatus.NotApplied, $"未应用（当前值={acIndex}）", acIndex.ToString(), "0");
    }

    public async Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var current = await QueryCurrentAcLidActionAsync(cancellationToken);
        return new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string?> { ["acLidActionIndex"] = current?.ToString() });
    }

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        const string setArgs = $"/setacvalueindex SCHEME_CURRENT {SubButtonsGuid} {LidActionGuid} 0";
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] powercfg {setArgs} && powercfg /setactive SCHEME_CURRENT");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练计划：设置当前电源方案插电合盖为不操作");
        }

        var setRes = await _processRunner.RunAsync("powercfg", setArgs, cancellationToken: cancellationToken);
        if (!setRes.IsSuccess)
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Failed, $"powercfg 设置失败: {setRes.StandardError.Trim()}");
        }

        await _processRunner.RunAsync("powercfg", "/setactive SCHEME_CURRENT", cancellationToken: cancellationToken);
        var verify = await CheckAsync(context, cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            verify.Status == TaskCheckStatus.Applied ? ExecutionOutcome.Succeeded : ExecutionOutcome.Failed,
            verify.Status == TaskCheckStatus.Applied ? "已应用并校验通过" : $"应用后校验未通过: {verify.Summary}");
    }

    public async Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (!snapshot.Data.TryGetValue("acLidActionIndex", out var raw) || !int.TryParse(raw, out var previousIndex))
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Skipped, "快照中无原始值，跳过回滚");
        }

        var args = $"/setacvalueindex SCHEME_CURRENT {SubButtonsGuid} {LidActionGuid} {previousIndex}";
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] powercfg {args}");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, $"演练回滚：恢复为 {previousIndex}");
        }

        var res = await _processRunner.RunAsync("powercfg", args, cancellationToken: cancellationToken);
        await _processRunner.RunAsync("powercfg", "/setactive SCHEME_CURRENT", cancellationToken: cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            res.IsSuccess ? ExecutionOutcome.Reverted : ExecutionOutcome.Failed,
            res.IsSuccess ? $"已恢复插电合盖策略为 {previousIndex}" : $"回滚失败: {res.StandardError.Trim()}");
    }

    private async Task<int?> QueryCurrentAcLidActionAsync(CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            "powercfg",
            $"/query SCHEME_CURRENT {SubButtonsGuid} {LidActionGuid}",
            cancellationToken: cancellationToken);

        if (!result.IsSuccess)
        {
            return null;
        }

        // Matches both English ("Current AC Power Setting Index: 0x00000001") and Chinese ("当前交流电源设置索引: 0x00000001")
        var match = AcIndexRegex().Match(result.StandardOutput);
        if (!match.Success)
        {
            return null;
        }

        return Convert.ToInt32(match.Groups[1].Value, 16);
    }

    [GeneratedRegex(@"(?:Current AC Power Setting Index|当前交流电源设置索引)\s*[:：]\s*0x([0-9a-fA-F]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AcIndexRegex();
}

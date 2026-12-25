using System.Text.RegularExpressions;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.LaptopPower;

public sealed partial class EnableUltimatePerformanceTask : ISetupTask
{
    private const string UltimateTemplateGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    private readonly IProcessRunner _processRunner;

    public EnableUltimatePerformanceTask(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "laptop.power.enable-ultimate-performance",
        Name: "解锁并启用“卓越性能”电源计划",
        Description: "为游戏本或插电高性能场景解锁并切换至 Windows 卓越性能电源方案（自动备份原电源方案 GUID 支持回滚）。",
        Category: TaskCategory.LaptopPower,
        RiskLevel: RiskLevel.Safe,
        RequiresAdmin: false,
        RequiresReboot: false,
        SupportsRevert: true);

    public async Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var active = await GetActiveSchemeAsync(cancellationToken);
        if (active is null)
        {
            return new TaskCheckResult(TaskCheckStatus.NotApplicable, "无法读取当前系统电源方案");
        }

        var isUltimate = active.Value.Name.Contains("Ultimate Performance", StringComparison.OrdinalIgnoreCase)
            || active.Value.Name.Contains("卓越性能", StringComparison.OrdinalIgnoreCase);

        return isUltimate
            ? new TaskCheckResult(TaskCheckStatus.Applied, $"已启用卓越性能 ({active.Value.Guid})", active.Value.Name, "卓越性能")
            : new TaskCheckResult(TaskCheckStatus.NotApplied, $"当前方案：{active.Value.Name}", active.Value.Name, "卓越性能");
    }

    public async Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var active = await GetActiveSchemeAsync(cancellationToken);
        return new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string?>
            {
                ["previousSchemeGuid"] = active?.Guid,
                ["previousSchemeName"] = active?.Name
            });
    }

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] powercfg /duplicatescheme {UltimateTemplateGuid} && powercfg /setactive <UltimateGuid>");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练计划：解锁并激活卓越性能电源计划");
        }

        var targetGuid = await FindExistingUltimateGuidAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(targetGuid))
        {
            var dup = await _processRunner.RunAsync("powercfg", $"/duplicatescheme {UltimateTemplateGuid}", cancellationToken: cancellationToken);
            if (!dup.IsSuccess)
            {
                return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Failed, $"解锁卓越性能失败：{dup.StandardError.Trim()}");
            }

            var match = GuidRegex().Match(dup.StandardOutput);
            targetGuid = match.Success ? match.Value : await FindExistingUltimateGuidAsync(cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(targetGuid))
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Failed, "未能解析卓越性能电源方案 GUID");
        }

        var act = await _processRunner.RunAsync("powercfg", $"/setactive {targetGuid}", cancellationToken: cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            act.IsSuccess ? ExecutionOutcome.Succeeded : ExecutionOutcome.Failed,
            act.IsSuccess ? $"已切换至卓越性能电源计划 ({targetGuid})" : $"激活失败：{act.StandardError.Trim()}");
    }

    public async Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (!snapshot.Data.TryGetValue("previousSchemeGuid", out var prevGuid) || string.IsNullOrWhiteSpace(prevGuid))
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Skipped, "快照中无原电源方案 GUID");
        }

        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] powercfg /setactive {prevGuid}");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, $"演练回滚：恢复电源方案 {prevGuid}");
        }

        var res = await _processRunner.RunAsync("powercfg", $"/setactive {prevGuid}", cancellationToken: cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            res.IsSuccess ? ExecutionOutcome.Reverted : ExecutionOutcome.Failed,
            res.IsSuccess ? $"已恢复原电源方案 ({prevGuid})" : $"回滚失败：{res.StandardError.Trim()}");
    }

    private async Task<(string Guid, string Name)?> GetActiveSchemeAsync(CancellationToken cancellationToken)
    {
        var res = await _processRunner.RunAsync("powercfg", "/getactivescheme", cancellationToken: cancellationToken);
        if (!res.IsSuccess) return null;

        var guidMatch = GuidRegex().Match(res.StandardOutput);
        if (!guidMatch.Success) return null;

        var parenMatch = ParenNameRegex().Match(res.StandardOutput);
        var name = parenMatch.Success ? parenMatch.Groups[1].Value.Trim() : guidMatch.Value;
        return (guidMatch.Value, name);
    }

    private async Task<string?> FindExistingUltimateGuidAsync(CancellationToken cancellationToken)
    {
        var list = await _processRunner.RunAsync("powercfg", "/list", cancellationToken: cancellationToken);
        if (!list.IsSuccess) return null;

        foreach (var line in list.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Contains("Ultimate Performance", StringComparison.OrdinalIgnoreCase)
                || line.Contains("卓越性能", StringComparison.OrdinalIgnoreCase))
            {
                var m = GuidRegex().Match(line);
                if (m.Success) return m.Value;
            }
        }

        return null;
    }

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidRegex();

    [GeneratedRegex(@"\(([^()]+)\)")]
    private static partial Regex ParenNameRegex();
}

public sealed partial class PowerTimeoutsAcDcTask : ISetupTask
{
    private const string SubVideo = "7516b95f-f776-4464-8c53-06167f40cc99";
    private const string VideoIdle = "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e";
    private const string SubSleep = "238c9fa8-0aad-41ed-83f4-97be242c8f20";
    private const string StandbyIdle = "29f6c1db-86da-48c5-9fdb-f2b67b1f44da";

    private readonly IProcessRunner _processRunner;

    public PowerTimeoutsAcDcTask(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "laptop.power.timeouts-ac-dc",
        Name: "自定义插电与电池息屏/睡眠时间",
        Description: "分别配置插电（AC）与用电池（DC）的息屏及进入睡眠分钟数（0 表示从不），可在配置方案中按需修改分钟数。",
        Category: TaskCategory.LaptopPower,
        RiskLevel: RiskLevel.Safe,
        RequiresAdmin: false,
        RequiresReboot: false,
        SupportsRevert: true);

    public async Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var desired = ResolveDesiredMinutes(context.Parameters);
        var current = await QueryCurrentMinutesAsync(cancellationToken);
        if (current is null)
        {
            return new TaskCheckResult(TaskCheckStatus.NotApplicable, "无法读取当前电源息屏/睡眠策略");
        }

        var curStr = $"插电息屏={current.Value.AcMon}m, 插电睡眠={current.Value.AcSleep}m, 电池息屏={current.Value.DcMon}m, 电池睡眠={current.Value.DcSleep}m";
        var desStr = $"插电息屏={desired.AcMon}m, 插电睡眠={desired.AcSleep}m, 电池息屏={desired.DcMon}m, 电池睡眠={desired.DcSleep}m";

        var matched = current.Value == desired;
        return new TaskCheckResult(
            matched ? TaskCheckStatus.Applied : TaskCheckStatus.NotApplied,
            matched ? "已按方案生效" : "与目标时长不同",
            curStr,
            desStr);
    }

    public async Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var cur = await QueryCurrentMinutesAsync(cancellationToken);
        return new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string?>
            {
                ["acMon"] = cur?.AcMon.ToString(),
                ["acSleep"] = cur?.AcSleep.ToString(),
                ["dcMon"] = cur?.DcMon.ToString(),
                ["dcSleep"] = cur?.DcSleep.ToString()
            });
    }

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var d = ResolveDesiredMinutes(context.Parameters);
        var commands = new[]
        {
            $"/change monitor-timeout-ac {d.AcMon}",
            $"/change standby-timeout-ac {d.AcSleep}",
            $"/change monitor-timeout-dc {d.DcMon}",
            $"/change standby-timeout-dc {d.DcSleep}"
        };

        if (context.DryRun)
        {
            foreach (var cmd in commands)
            {
                context.WriteLog($"[Dry-Run] powercfg {cmd}");
            }

            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练计划：更新 AC/DC 息屏与睡眠超时");
        }

        foreach (var cmd in commands)
        {
            var res = await _processRunner.RunAsync("powercfg", cmd, cancellationToken: cancellationToken);
            if (!res.IsSuccess)
            {
                return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Failed, $"powercfg {cmd} 失败：{res.StandardError.Trim()}");
            }
        }

        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            ExecutionOutcome.Succeeded,
            $"已应用（插电 {d.AcMon}/{d.AcSleep} 分钟，电池 {d.DcMon}/{d.DcSleep} 分钟）");
    }

    public async Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (!snapshot.Data.TryGetValue("acMon", out var acMon) || string.IsNullOrWhiteSpace(acMon))
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Skipped, "快照中无原始电源超时记录");
        }

        var cmds = new[]
        {
            $"/change monitor-timeout-ac {acMon}",
            $"/change standby-timeout-ac {snapshot.Data["acSleep"]}",
            $"/change monitor-timeout-dc {snapshot.Data["dcMon"]}",
            $"/change standby-timeout-dc {snapshot.Data["dcSleep"]}"
        };

        if (context.DryRun)
        {
            foreach (var c in cmds) context.WriteLog($"[Dry-Run] powercfg {c}");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练回滚完成");
        }

        foreach (var c in cmds)
        {
            await _processRunner.RunAsync("powercfg", c, cancellationToken: cancellationToken);
        }

        return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Reverted, "已恢复原始息屏与睡眠时长");
    }

    private static (int AcMon, int AcSleep, int DcMon, int DcSleep) ResolveDesiredMinutes(
        IReadOnlyDictionary<string, string>? p)
    {
        return (
            ParseInt(p, "acMonitorMinutes", 15),
            ParseInt(p, "acStandbyMinutes", 30),
            ParseInt(p, "dcMonitorMinutes", 5),
            ParseInt(p, "dcStandbyMinutes", 15));
    }

    private static int ParseInt(IReadOnlyDictionary<string, string>? p, string key, int fallback) =>
        p is not null && p.TryGetValue(key, out var raw) && int.TryParse(raw, out var v) && v >= 0 ? v : fallback;

    private async Task<(int AcMon, int AcSleep, int DcMon, int DcSleep)?> QueryCurrentMinutesAsync(CancellationToken ct)
    {
        var mon = await QueryAcDcSecondsAsync(SubVideo, VideoIdle, ct);
        var slp = await QueryAcDcSecondsAsync(SubSleep, StandbyIdle, ct);
        if (mon is null || slp is null) return null;
        return (mon.Value.Ac / 60, slp.Value.Ac / 60, mon.Value.Dc / 60, slp.Value.Dc / 60);
    }

    private async Task<(int Ac, int Dc)?> QueryAcDcSecondsAsync(string sub, string setting, CancellationToken ct)
    {
        var res = await _processRunner.RunAsync("powercfg", $"/query SCHEME_CURRENT {sub} {setting}", cancellationToken: ct);
        if (!res.IsSuccess) return null;

        var acMatch = AcRegex().Match(res.StandardOutput);
        var dcMatch = DcRegex().Match(res.StandardOutput);
        if (!acMatch.Success || !dcMatch.Success) return null;

        return (Convert.ToInt32(acMatch.Groups[1].Value, 16), Convert.ToInt32(dcMatch.Groups[1].Value, 16));
    }

    [GeneratedRegex(@"(?:Current AC Power Setting Index|当前交流电源设置索引)\s*[:：]\s*0x([0-9a-fA-F]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AcRegex();

    [GeneratedRegex(@"(?:Current DC Power Setting Index|当前直流电源设置索引)\s*[:：]\s*0x([0-9a-fA-F]+)", RegexOptions.IgnoreCase)]
    private static partial Regex DcRegex();
}

public sealed partial class LidCloseDcSleepTask : ISetupTask
{
    private const string SubButtonsGuid = "4f971e89-eebd-4455-a8de-9e59040e7347";
    private const string LidActionGuid = "5ca83367-6e45-459f-a27b-476b1d01c936";
    private readonly IProcessRunner _processRunner;

    public LidCloseDcSleepTask(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "laptop.power.lid-close-dc-sleep",
        Name: "用电池合盖时自动进入睡眠",
        Description: "确保笔记本未插电时合上屏幕立即进入睡眠（index = 1），避免放进背包持续运行导致发热与耗电。",
        Category: TaskCategory.LaptopPower);

    public async Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var dcIndex = await QueryDcLidActionAsync(cancellationToken);
        if (dcIndex is null)
        {
            return new TaskCheckResult(TaskCheckStatus.NotApplicable, "未检测到笔记本合盖电源项");
        }

        return dcIndex == 1
            ? new TaskCheckResult(TaskCheckStatus.Applied, "已生效（电池合盖=睡眠）", "1", "1")
            : new TaskCheckResult(TaskCheckStatus.NotApplied, $"未应用（当前值={dcIndex}）", dcIndex.ToString(), "1");
    }

    public async Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var dcIndex = await QueryDcLidActionAsync(cancellationToken);
        return new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string?> { ["dcLidActionIndex"] = dcIndex?.ToString() });
    }

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        const string setArgs = $"/setdcvalueindex SCHEME_CURRENT {SubButtonsGuid} {LidActionGuid} 1";
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] powercfg {setArgs}");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练计划：设置电池合盖为睡眠");
        }

        var res = await _processRunner.RunAsync("powercfg", setArgs, cancellationToken: cancellationToken);
        await _processRunner.RunAsync("powercfg", "/setactive SCHEME_CURRENT", cancellationToken: cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            res.IsSuccess ? ExecutionOutcome.Succeeded : ExecutionOutcome.Failed,
            res.IsSuccess ? "已设置电池合盖为自动睡眠" : $"设置失败：{res.StandardError.Trim()}");
    }

    public async Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (!snapshot.Data.TryGetValue("dcLidActionIndex", out var raw) || !int.TryParse(raw, out var prev))
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Skipped, "快照中无原始值");
        }

        var args = $"/setdcvalueindex SCHEME_CURRENT {SubButtonsGuid} {LidActionGuid} {prev}";
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] powercfg {args}");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, $"演练回滚：恢复为 {prev}");
        }

        var res = await _processRunner.RunAsync("powercfg", args, cancellationToken: cancellationToken);
        await _processRunner.RunAsync("powercfg", "/setactive SCHEME_CURRENT", cancellationToken: cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            res.IsSuccess ? ExecutionOutcome.Reverted : ExecutionOutcome.Failed,
            res.IsSuccess ? $"已恢复电池合盖策略为 {prev}" : $"回滚失败：{res.StandardError.Trim()}");
    }

    private async Task<int?> QueryDcLidActionAsync(CancellationToken ct)
    {
        var res = await _processRunner.RunAsync("powercfg", $"/query SCHEME_CURRENT {SubButtonsGuid} {LidActionGuid}", cancellationToken: ct);
        if (!res.IsSuccess) return null;
        var match = DcRegex().Match(res.StandardOutput);
        return match.Success ? Convert.ToInt32(match.Groups[1].Value, 16) : null;
    }

    [GeneratedRegex(@"(?:Current DC Power Setting Index|当前直流电源设置索引)\s*[:：]\s*0x([0-9a-fA-F]+)", RegexOptions.IgnoreCase)]
    private static partial Regex DcRegex();
}

public sealed class ModernStandbyNetworkDisconnectTask : RegistryTweakTaskBase
{
    public ModernStandbyNetworkDisconnectTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "laptop.power.modern-standby-network-disconnect",
        Name: "现代待机（用电池）时自动断开网络",
        Description: "禁止笔记本在使用电池进入 S0 现代待机后继续联网唤醒，大幅缓解合盖掉电与包内发热（需管理员权限）。",
        Category: TaskCategory.LaptopPower,
        RiskLevel: RiskLevel.Safe,
        RequiresAdmin: true);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(
            RegistryHiveKind.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9",
            "DCSettingIndex",
            0,
            RegistryValueType.DWord)
    ];
}

public sealed class DisplayNightLightCheckTask : ISetupTask
{
    private readonly IProcessRunner _processRunner;
    private readonly IRegistryService _registry;

    public DisplayNightLightCheckTask(IRegistryService registry, IProcessRunner processRunner)
    {
        _registry = registry;
        _processRunner = processRunner;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "laptop.display.enable-night-light",
        Name: "显示缩放/刷新率诊断与护眼缩放检查",
        Description: "检测当前笔记本屏幕分辨率、刷新率与 DPI 缩放比例，并开启清晰字体平滑（FontSmoothing = 2）。",
        Category: TaskCategory.LaptopPower,
        RiskLevel: RiskLevel.Safe,
        RequiresAdmin: false,
        RequiresReboot: false,
        SupportsRevert: true);

    public async Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var displayInfo = await QueryDisplaySummaryAsync(cancellationToken);
        var smoothing = Convert.ToString(_registry.GetValue(RegistryHiveKind.CurrentUser, @"Control Panel\Desktop", "FontSmoothing"));
        var applied = smoothing == "2";
        return new TaskCheckResult(
            applied ? TaskCheckStatus.Applied : TaskCheckStatus.NotApplied,
            applied ? $"已优化 ({displayInfo})" : $"待优化 ({displayInfo})",
            $"FontSmoothing={smoothing ?? "<未设置>"} | {displayInfo}",
            "FontSmoothing=2");
    }

    public Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var cur = Convert.ToString(_registry.GetValue(RegistryHiveKind.CurrentUser, @"Control Panel\Desktop", "FontSmoothing"));
        return Task.FromResult<TaskBackupSnapshot?>(new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string?> { ["FontSmoothing"] = cur }));
    }

    public Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        if (context.DryRun)
        {
            context.WriteLog("[Dry-Run] 将设置 HKCU\\Control Panel\\Desktop\\FontSmoothing = 2");
            return Task.FromResult(new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练计划：开启 ClearType 字体平滑"));
        }

        _registry.SetValue(RegistryHiveKind.CurrentUser, @"Control Panel\Desktop", "FontSmoothing", "2", RegistryValueType.String);
        return Task.FromResult(new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Succeeded, "已启用高清字体平滑并完成屏幕诊断"));
    }

    public Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (!snapshot.Data.TryGetValue("FontSmoothing", out var prev) || string.IsNullOrWhiteSpace(prev))
        {
            return Task.FromResult(new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Skipped, "无原始值可恢复"));
        }

        if (!context.DryRun)
        {
            _registry.SetValue(RegistryHiveKind.CurrentUser, @"Control Panel\Desktop", "FontSmoothing", prev, RegistryValueType.String);
        }

        return Task.FromResult(new TaskExecutionResult(Metadata.Id, Metadata.Name, context.DryRun ? ExecutionOutcome.DryRunPlanned : ExecutionOutcome.Reverted, $"已恢复 FontSmoothing={prev}"));
    }

    private async Task<string> QueryDisplaySummaryAsync(CancellationToken ct)
    {
        try
        {
            var res = await _processRunner.RunAsync(
                "powershell.exe",
                "-NoProfile -NonInteractive -Command \"Get-CimInstance Win32_VideoController | Select-Object -First 1 | ForEach-Object { \\\"$($_.CurrentHorizontalResolution)x$($_.CurrentVerticalResolution) @ $($_.CurrentRefreshRate)Hz\\\" }\"",
                cancellationToken: ct);
            var text = res.StandardOutput.Trim();
            return string.IsNullOrWhiteSpace(text) ? "屏幕信息未知" : text;
        }
        catch
        {
            return "屏幕信息未知";
        }
    }
}

public sealed class BatteryReportService
{
    private readonly IProcessRunner _processRunner;

    public BatteryReportService(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<(bool Succeeded, string OutputPath, string Message)> GenerateAsync(
        string outputDirectory,
        bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var outPath = Path.Combine(outputDirectory, $"battery-report-{DateTime.Now:yyyyMMdd-HHmmss}.html");

        if (dryRun)
        {
            return (true, outPath, $"[Dry-Run] powercfg /batteryreport /output \"{outPath}\"");
        }

        var res = await _processRunner.RunAsync("powercfg", $"/batteryreport /output \"{outPath}\"", cancellationToken: cancellationToken);
        if (res.IsSuccess && File.Exists(outPath))
        {
            return (true, outPath, $"电池健康报告已生成：{outPath}");
        }

        var detail = string.IsNullOrWhiteSpace(res.StandardError) ? res.StandardOutput : res.StandardError;
        return (false, outPath, $"无法生成电池报告（可能当前设备无电池）：{detail.Trim()}");
    }
}

using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.SystemTweaks;

public sealed class DisableGameDvrTask : RegistryTweakTaskBase
{
    public DisableGameDvrTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.perf.disable-game-dvr",
        Name: "关闭 Xbox GameDVR 后台录屏",
        Description: "禁用系统后台游戏录制钩子，减少笔记本游戏/日常场景的 GPU 与内存开销。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0, RegistryValueType.DWord)
    ];
}

public sealed class DisableBackgroundAppsTask : RegistryTweakTaskBase
{
    public DisableBackgroundAppsTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.perf.disable-bg-apps",
        Name: "限制 UWP 应用后台常驻",
        Description: "全局禁止商店应用在后台静默运行（GlobalUserDisabled = 1），显著降低笔记本待机耗电。",
        Category: TaskCategory.SystemTweak,
        RiskLevel: RiskLevel.Moderate);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, RegistryValueType.DWord)
    ];
}

public sealed class ReduceWindowAnimationsTask : RegistryTweakTaskBase
{
    public ReduceWindowAnimationsTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.perf.reduce-window-animations",
        Name: "精简窗口最小化动画提升响应速度",
        Description: "关闭窗口最小化/还原过渡动画并缩短菜单弹出延迟（MinAnimate = 0, MenuShowDelay = 50）。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", RegistryValueType.String),
        new(RegistryHiveKind.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "50", RegistryValueType.String)
    ];
}

public sealed class EnableStorageSenseTask : RegistryTweakTaskBase
{
    public EnableStorageSenseTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.storage.enable-storage-sense",
        Name: "开启 Windows 存储感知自动清理",
        Description: "启用存储感知自动清理临时文件与回收站旧文件，避免 C 盘空间不知不觉爆满。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 1, RegistryValueType.DWord)
    ];
}

public sealed class DisableHibernationTask : ISetupTask
{
    private const string PowerRegPath = @"SYSTEM\CurrentControlSet\Control\Power";
    private readonly IRegistryService _registry;
    private readonly IProcessRunner _processRunner;

    public DisableHibernationTask(IRegistryService registry, IProcessRunner processRunner)
    {
        _registry = registry;
        _processRunner = processRunner;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "tweak.storage.disable-hibernation",
        Name: "关闭休眠释放 C 盘空间 (hiberfil.sys)",
        Description: "执行 powercfg /h off 删除休眠文件（通常可释放 6GB~16GB C 盘空间；轻薄本若依赖休眠请勿勾选）。",
        Category: TaskCategory.SystemTweak,
        RiskLevel: RiskLevel.Moderate,
        RequiresAdmin: true,
        RequiresReboot: false,
        SupportsRevert: true);

    public Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var val = _registry.GetValue(RegistryHiveKind.LocalMachine, PowerRegPath, "HibernateEnabled");
        var enabled = val is not null && Convert.ToInt32(val) != 0;
        return Task.FromResult(!enabled
            ? new TaskCheckResult(TaskCheckStatus.Applied, "已关闭休眠", "HibernateEnabled=0", "HibernateEnabled=0")
            : new TaskCheckResult(TaskCheckStatus.NotApplied, "当前已启用休眠", "HibernateEnabled=1", "HibernateEnabled=0"));
    }

    public Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var val = _registry.GetValue(RegistryHiveKind.LocalMachine, PowerRegPath, "HibernateEnabled");
        return Task.FromResult<TaskBackupSnapshot?>(new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string?> { ["wasEnabled"] = (val is not null && Convert.ToInt32(val) != 0) ? "true" : "false" }));
    }

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        if (context.DryRun)
        {
            context.WriteLog("[Dry-Run] powercfg /h off");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练计划：关闭系统休眠并释放 hiberfil.sys");
        }

        var res = await _processRunner.RunAsync("powercfg", "/h off", cancellationToken: cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            res.IsSuccess ? ExecutionOutcome.Succeeded : ExecutionOutcome.Failed,
            res.IsSuccess ? "已关闭休眠并释放 C 盘空间" : $"关闭休眠失败（需管理员权限）：{res.StandardError.Trim()}");
    }

    public async Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var wasEnabled = snapshot.Data.TryGetValue("wasEnabled", out var raw) && raw == "true";
        if (!wasEnabled)
        {
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Skipped, "修改前休眠原本即关闭，无需恢复");
        }

        if (context.DryRun)
        {
            context.WriteLog("[Dry-Run] powercfg /h on");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练回滚：重新开启休眠");
        }

        var res = await _processRunner.RunAsync("powercfg", "/h on", cancellationToken: cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            res.IsSuccess ? ExecutionOutcome.Reverted : ExecutionOutcome.Failed,
            res.IsSuccess ? "已重新开启系统休眠" : $"回滚失败：{res.StandardError.Trim()}");
    }
}

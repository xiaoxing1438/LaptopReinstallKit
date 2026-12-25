using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.SystemTweaks;

public sealed class ShowHiddenFilesTask : RegistryTweakTaskBase
{
    public ShowHiddenFilesTask(IRegistryService registry) : base(registry)
    {
    }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.explorer.show-hidden-files",
        Name: "显示隐藏的文件和文件夹",
        Description: "在资源管理器中显示隐藏文件和文件夹（Hidden = 1），方便查看 AppData 与配置文件。",
        Category: TaskCategory.SystemTweak,
        RiskLevel: RiskLevel.Safe,
        RequiresAdmin: false,
        RequiresReboot: false,
        SupportsRevert: true);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(
            RegistryHiveKind.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "Hidden",
            1,
            RegistryValueType.DWord)
    ];
}

public sealed class ClassicContextMenuTask : ISetupTask
{
    private const string ClsidKeyPath = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    private const string InprocKeyPath = ClsidKeyPath + @"\InprocServer32";

    private readonly IRegistryService _registry;

    public ClassicContextMenuTask(IRegistryService registry)
    {
        _registry = registry;
    }

    public TaskMetadata Metadata { get; } = new(
        Id: "tweak.explorer.classic-context-menu",
        Name: "恢复 Windows 10 经典右键菜单",
        Description: "关闭 Windows 11 折叠右键菜单，直接展开完整右键选项（需重启资源管理器或注销生效）。",
        Category: TaskCategory.SystemTweak,
        RiskLevel: RiskLevel.Safe,
        RequiresAdmin: false,
        RequiresReboot: true,
        SupportsRevert: true);

    public Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var exists = _registry.SubKeyExists(RegistryHiveKind.CurrentUser, InprocKeyPath)
            && string.Equals(Convert.ToString(_registry.GetValue(RegistryHiveKind.CurrentUser, InprocKeyPath, string.Empty)), string.Empty);

        return Task.FromResult(exists
            ? new TaskCheckResult(TaskCheckStatus.Applied, "已启用经典右键菜单", "已注册 InprocServer32", "已注册 InprocServer32")
            : new TaskCheckResult(TaskCheckStatus.NotApplied, "当前为 Win11 默认右键菜单", "未注册", "已注册 InprocServer32"));
    }

    public Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var existed = _registry.SubKeyExists(RegistryHiveKind.CurrentUser, ClsidKeyPath);
        return Task.FromResult<TaskBackupSnapshot?>(new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string?> { ["clsidExisted"] = existed ? "true" : "false" }));
    }

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] 将创建注册表项 HKCU\\{InprocKeyPath} 默认值为空字符串");
            return new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练计划：注册经典右键菜单 CLSID");
        }

        _registry.CreateSubKey(RegistryHiveKind.CurrentUser, InprocKeyPath);
        _registry.SetValue(RegistryHiveKind.CurrentUser, InprocKeyPath, string.Empty, string.Empty, RegistryValueType.String);
        context.WriteLog($"已创建 HKCU\\{InprocKeyPath}（重启资源管理器后生效）");

        var verify = await CheckAsync(context, cancellationToken);
        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            verify.Status == TaskCheckStatus.Applied ? ExecutionOutcome.Succeeded : ExecutionOutcome.Failed,
            verify.Status == TaskCheckStatus.Applied ? "已应用（重启资源管理器或重新登录后生效）" : "应用后校验失败");
    }

    public Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var existed = snapshot.Data.TryGetValue("clsidExisted", out var raw) && raw == "true";
        if (context.DryRun)
        {
            context.WriteLog($"[Dry-Run] 将{(existed ? "保留" : "删除")} HKCU\\{ClsidKeyPath}");
            return Task.FromResult(new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.DryRunPlanned, "演练回滚完成"));
        }

        if (!existed)
        {
            _registry.DeleteSubKeyTree(RegistryHiveKind.CurrentUser, ClsidKeyPath);
            context.WriteLog($"已删除 HKCU\\{ClsidKeyPath}，恢复 Win11 默认右键菜单");
        }

        return Task.FromResult(new TaskExecutionResult(Metadata.Id, Metadata.Name, ExecutionOutcome.Reverted, "已恢复默认右键菜单"));
    }
}

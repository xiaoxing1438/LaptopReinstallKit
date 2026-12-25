using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.SystemTweaks;

public sealed class ExplorerOpenThisPcTask : RegistryTweakTaskBase
{
    public ExplorerOpenThisPcTask(IRegistryService registry) : base(registry)
    {
    }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.explorer.open-this-pc",
        Name: "资源管理器默认打开“此电脑”",
        Description: "将文件资源管理器默认启动视图从“主页/快速访问”改为“此电脑”（LaunchTo = 1）。",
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
            "LaunchTo",
            1,
            RegistryValueType.DWord)
    ];
}

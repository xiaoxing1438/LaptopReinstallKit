using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.SystemTweaks;

public sealed class ShowFileExtensionsTask : RegistryTweakTaskBase
{
    public ShowFileExtensionsTask(IRegistryService registry) : base(registry)
    {
    }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.explorer.show-file-extensions",
        Name: "显示已知文件类型的扩展名",
        Description: "在 Windows 资源管理器中始终显示文件后缀名（HideFileExt = 0），防止误点伪装文件。",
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
            "HideFileExt",
            0,
            RegistryValueType.DWord)
    ];
}

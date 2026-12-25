using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.SystemTweaks;

public sealed class DisableTipsAndSuggestionsTask : RegistryTweakTaskBase
{
    private const string CdmPath = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string ExplorerAdvancedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    public DisableTipsAndSuggestionsTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.ads.disable-tips-and-suggestions",
        Name: "关闭锁屏广告、开始菜单推荐与设置页建议",
        Description: "统一关闭 ContentDeliveryManager 推送的锁屏提示、开始菜单推荐应用及“设置”中的建议内容。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, CdmPath, "RotatingLockScreenOverlayEnabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, CdmPath, "SoftLandingEnabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, CdmPath, "SubscribedContent-338388Enabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, CdmPath, "SubscribedContent-338389Enabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, CdmPath, "SubscribedContent-338393Enabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, CdmPath, "SubscribedContent-353694Enabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, CdmPath, "SubscribedContent-353696Enabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, CdmPath, "SystemPaneSuggestionsEnabled", 0, RegistryValueType.DWord),
        new(RegistryHiveKind.CurrentUser, ExplorerAdvancedPath, "Start_IrisRecommendations", 0, RegistryValueType.DWord)
    ];
}

public sealed class DesktopShowThisPcIconTask : RegistryTweakTaskBase
{
    public DesktopShowThisPcIconTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.desktop.show-this-pc-icon",
        Name: "桌面显示“此电脑”图标",
        Description: "在桌面自动开启“此电脑”系统图标（0 = 显示）。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel", "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", 0, RegistryValueType.DWord)
    ];
}

public sealed class DesktopShowControlPanelIconTask : RegistryTweakTaskBase
{
    public DesktopShowControlPanelIconTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.desktop.show-control-panel-icon",
        Name: "桌面显示“控制面板”图标",
        Description: "在桌面开启经典“控制面板”快捷图标。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel", "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", 0, RegistryValueType.DWord)
    ];
}

public sealed class DesktopShowNetworkIconTask : RegistryTweakTaskBase
{
    public DesktopShowNetworkIconTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.desktop.show-network-icon",
        Name: "桌面显示“网络”图标",
        Description: "在桌面开启“网络”图标，方便访问局域网共享与 NAS。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel", "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", 0, RegistryValueType.DWord)
    ];
}

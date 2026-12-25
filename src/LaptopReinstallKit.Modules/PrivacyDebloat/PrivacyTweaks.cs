using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.PrivacyDebloat;

public sealed class DisableAdvertisingIdTask : RegistryTweakTaskBase
{
    public DisableAdvertisingIdTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "privacy.disable-advertising-id",
        Name: "关闭 Windows 广告 ID 追踪",
        Description: "禁止应用使用系统广告 ID 推送个性化广告（AdvertisingInfo\\Enabled = 0）。",
        Category: TaskCategory.PrivacyDebloat);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, RegistryValueType.DWord)
    ];
}

public sealed class DisableTailoredExperiencesTask : RegistryTweakTaskBase
{
    public DisableTailoredExperiencesTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "privacy.disable-tailored-experiences",
        Name: "关闭基于诊断数据的定制体验",
        Description: "禁止微软利用诊断数据推送个性化技巧与广告建议。",
        Category: TaskCategory.PrivacyDebloat);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, RegistryValueType.DWord)
    ];
}

public sealed class DisableTelemetryTask : RegistryTweakTaskBase
{
    public DisableTelemetryTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "privacy.disable-telemetry",
        Name: "将系统诊断与遥测降至最低",
        Description: "通过组策略键将 AllowTelemetry 设为 0（需管理员权限），显著减少后台遥测上传。",
        Category: TaskCategory.PrivacyDebloat,
        RiskLevel: RiskLevel.Moderate,
        RequiresAdmin: true);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, RegistryValueType.DWord)
    ];
}

public sealed class WindowsUpdateNoAutoRebootTask : RegistryTweakTaskBase
{
    public WindowsUpdateNoAutoRebootTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "privacy.wu.no-auto-reboot-with-users",
        Name: "禁止 Windows 更新在登录状态下自动重启",
        Description: "设置登录用户期间禁止计划更新强制重启，并将活跃时间设为 08:00–23:00（需管理员权限）。",
        Category: TaskCategory.PrivacyDebloat,
        RiskLevel: RiskLevel.Moderate,
        RequiresAdmin: true);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1, RegistryValueType.DWord),
        new(RegistryHiveKind.LocalMachine, @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "ActiveHoursStart", 8, RegistryValueType.DWord),
        new(RegistryHiveKind.LocalMachine, @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "ActiveHoursEnd", 23, RegistryValueType.DWord)
    ];
}

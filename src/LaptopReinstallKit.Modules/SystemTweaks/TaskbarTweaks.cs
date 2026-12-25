using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Tasks;

namespace LaptopReinstallKit.Modules.SystemTweaks;

public sealed class TaskbarAlignLeftTask : RegistryTweakTaskBase
{
    public TaskbarAlignLeftTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.taskbar.align-left",
        Name: "任务栏图标靠左对齐",
        Description: "将 Windows 11 居中任务栏调整为传统靠左对齐（TaskbarAl = 0）。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", 0, RegistryValueType.DWord)
    ];
}

public sealed class TaskbarHideWidgetsTask : RegistryTweakTaskBase
{
    public TaskbarHideWidgetsTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.taskbar.hide-widgets",
        Name: "隐藏任务栏小组件按钮",
        Description: "隐藏任务栏左下角新闻/天气小组件入口，减少误触与后台拉取（TaskbarDa = 0）。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0, RegistryValueType.DWord)
    ];
}

public sealed class TaskbarHideTaskViewTask : RegistryTweakTaskBase
{
    public TaskbarHideTaskViewTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.taskbar.hide-task-view",
        Name: "隐藏任务视图按钮",
        Description: "隐藏任务栏上的“任务视图”图标（快捷键 Win+Tab 仍可正常使用）。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowTaskViewButton", 0, RegistryValueType.DWord)
    ];
}

public sealed class TaskbarSearchIconOnlyTask : RegistryTweakTaskBase
{
    public TaskbarSearchIconOnlyTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.taskbar.search-icon-only",
        Name: "任务栏搜索栏改为仅显示图标",
        Description: "将宽大的任务栏搜索框精简为小图标，释放笔记本屏幕任务栏空间（SearchboxTaskbarMode = 1）。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1, RegistryValueType.DWord)
    ];
}

public sealed class TaskbarHideCopilotTask : RegistryTweakTaskBase
{
    public TaskbarHideCopilotTask(IRegistryService registry) : base(registry) { }

    public override TaskMetadata Metadata { get; } = new(
        Id: "tweak.taskbar.hide-copilot",
        Name: "隐藏任务栏 Copilot 按钮",
        Description: "隐藏任务栏上的 Copilot 图标（ShowCopilotButton = 0）。",
        Category: TaskCategory.SystemTweak);

    protected override IReadOnlyList<RegistryEntrySpec> Entries { get; } =
    [
        new(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotButton", 0, RegistryValueType.DWord)
    ];
}

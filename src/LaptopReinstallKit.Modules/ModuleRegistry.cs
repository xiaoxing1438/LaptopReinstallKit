using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Services;
using LaptopReinstallKit.Modules.BackupRestore;
using LaptopReinstallKit.Modules.Infrastructure;
using LaptopReinstallKit.Modules.LaptopPower;
using LaptopReinstallKit.Modules.PrivacyDebloat;
using LaptopReinstallKit.Modules.Software;
using LaptopReinstallKit.Modules.SystemTweaks;

namespace LaptopReinstallKit.Modules;

public sealed record RuntimeServices(
    TaskOrchestrator Orchestrator,
    WingetEnvironmentService WingetEnvironment,
    BatteryReportService BatteryReport,
    MigrationBackupService MigrationBackup,
    IBackupStore BackupStore);

public static class ModuleRegistry
{
    public static TaskOrchestrator CreateDefaultOrchestrator(string baseDirectory) =>
        CreateRuntimeServices(baseDirectory).Orchestrator;

    public static RuntimeServices CreateRuntimeServices(string baseDirectory)
    {
        var processRunner = new WindowsProcessRunner();
        var registryService = new WindowsRegistryService();
        var backupStore = new JsonFileBackupStore(Path.Combine(baseDirectory, "backups"));
        var restorePointService = new WindowsSystemRestorePointService(processRunner);

        var softwareInstaller = new HybridSoftwareInstaller(
            new WingetSoftwareProvider(processRunner),
            new LocalInstallerSoftwareProvider(processRunner));

        var tasks = CreateBuiltInTasks(registryService, processRunner);
        var orchestrator = new TaskOrchestrator(tasks, backupStore, softwareInstaller, restorePointService);

        return new RuntimeServices(
            orchestrator,
            new WingetEnvironmentService(processRunner),
            new BatteryReportService(processRunner),
            new MigrationBackupService(processRunner),
            backupStore);
    }

    public static IReadOnlyList<ISetupTask> CreateBuiltInTasks(
        IRegistryService registryService,
        IProcessRunner processRunner)
    {
        return
        [
            // System & UI Tweaks — Explorer
            new ShowFileExtensionsTask(registryService),
            new ShowHiddenFilesTask(registryService),
            new ExplorerOpenThisPcTask(registryService),
            new ClassicContextMenuTask(registryService),

            // System & UI Tweaks — Taskbar
            new TaskbarAlignLeftTask(registryService),
            new TaskbarHideWidgetsTask(registryService),
            new TaskbarHideTaskViewTask(registryService),
            new TaskbarSearchIconOnlyTask(registryService),
            new TaskbarHideCopilotTask(registryService),

            // System & UI Tweaks — Ads & Desktop Icons
            new DisableTipsAndSuggestionsTask(registryService),
            new DesktopShowThisPcIconTask(registryService),
            new DesktopShowControlPanelIconTask(registryService),
            new DesktopShowNetworkIconTask(registryService),

            // System & UI Tweaks — Performance & Storage
            new DisableGameDvrTask(registryService),
            new DisableBackgroundAppsTask(registryService),
            new ReduceWindowAnimationsTask(registryService),
            new EnableStorageSenseTask(registryService),
            new DisableHibernationTask(registryService, processRunner),

            // Privacy & Bloatware Removal
            new DisableAdvertisingIdTask(registryService),
            new DisableTailoredExperiencesTask(registryService),
            new DisableTelemetryTask(registryService),
            new WindowsUpdateNoAutoRebootTask(registryService),
            new RemoveBloatwareAppsTask(processRunner),

            // Laptop-Specific Power & Hardware
            new EnableUltimatePerformanceTask(processRunner),
            new PowerTimeoutsAcDcTask(processRunner),
            new LidCloseAcNothingTask(processRunner),
            new LidCloseDcSleepTask(processRunner),
            new ModernStandbyNetworkDisconnectTask(registryService),
            new DisplayNightLightCheckTask(registryService, processRunner)
        ];
    }
}

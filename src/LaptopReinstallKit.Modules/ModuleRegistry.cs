using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Services;
using LaptopReinstallKit.Modules.Infrastructure;
using LaptopReinstallKit.Modules.LaptopPower;
using LaptopReinstallKit.Modules.Software;
using LaptopReinstallKit.Modules.SystemTweaks;

namespace LaptopReinstallKit.Modules;

public static class ModuleRegistry
{
    public static TaskOrchestrator CreateDefaultOrchestrator(string baseDirectory)
    {
        var processRunner = new WindowsProcessRunner();
        var registryService = new WindowsRegistryService();
        var backupStore = new JsonFileBackupStore(Path.Combine(baseDirectory, "backups"));

        var softwareInstaller = new HybridSoftwareInstaller(
            new WingetSoftwareProvider(processRunner),
            new LocalInstallerSoftwareProvider(processRunner));

        var tasks = CreateBuiltInTasks(registryService, processRunner);
        return new TaskOrchestrator(tasks, backupStore, softwareInstaller);
    }

    public static IReadOnlyList<ISetupTask> CreateBuiltInTasks(
        IRegistryService registryService,
        IProcessRunner processRunner)
    {
        return
        [
            // System tweaks (starter verified samples; more to be added after user review)
            new ShowFileExtensionsTask(registryService),
            new ExplorerOpenThisPcTask(registryService),

            // Laptop power tweaks
            new LidCloseAcNothingTask(processRunner)
        ];
    }
}

using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Services;
using LaptopReinstallKit.Modules.SystemTweaks;
using Xunit;

namespace LaptopReinstallKit.Tests;

public sealed class CoreEngineTests
{
    [Fact]
    public async Task RegistryTweak_FullLifecycle_CheckBackupApplyVerifyRevert()
    {
        var fakeRegistry = new InMemoryRegistryService();
        // Initial Windows default: HideFileExt = 1 (extensions hidden)
        fakeRegistry.SetValue(
            RegistryHiveKind.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "HideFileExt",
            1,
            RegistryValueType.DWord);

        var task = new ShowFileExtensionsTask(fakeRegistry);
        var backupStore = new InMemoryBackupStore();
        var orchestrator = new TaskOrchestrator([task], backupStore);

        var profile = new SetupProfile
        {
            Name = "UnitTestProfile",
            Tasks = [new TaskItemConfig { Id = task.Metadata.Id, Enabled = true }]
        };

        var ctx = new TaskExecutionContext("run-001", DryRun: false, Path.GetTempPath(), profile.Settings);

        // 1. Check before apply
        var before = await task.CheckAsync(ctx);
        Assert.Equal(TaskCheckStatus.NotApplied, before.Status);

        // 2. Dry-Run must not mutate registry
        var dryReport = await orchestrator.ExecuteProfileAsync(profile, ctx with { DryRun = true });
        Assert.Single(dryReport.Results);
        Assert.Equal(ExecutionOutcome.DryRunPlanned, dryReport.Results[0].Outcome);
        Assert.Equal(1, fakeRegistry.GetValue(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));

        // 3. Apply and verify
        var applyReport = await orchestrator.ExecuteProfileAsync(profile, ctx);
        Assert.Single(applyReport.Results);
        Assert.Equal(ExecutionOutcome.Succeeded, applyReport.Results[0].Outcome);
        Assert.Equal(0, fakeRegistry.GetValue(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));

        // 4. Second run should skip idempotently
        var secondRun = await orchestrator.ExecuteProfileAsync(profile, ctx with { RunId = "run-002" });
        Assert.Equal(ExecutionOutcome.Skipped, secondRun.Results[0].Outcome);

        // 5. Revert restores original value (1)
        var revertResults = await orchestrator.RevertRunAsync("run-001", ctx);
        Assert.Single(revertResults);
        Assert.Equal(ExecutionOutcome.Reverted, revertResults[0].Outcome);
        Assert.Equal(1, fakeRegistry.GetValue(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));
    }

    [Fact]
    public async Task HybridSoftwareInstaller_RespectsPreferLocalAndFallback()
    {
        var winget = new FakeSoftwareProvider("Winget", canHandle: true, installed: false, succeed: true);
        var local = new FakeSoftwareProvider("LocalInstaller", canHandle: true, installed: false, succeed: false);

        var installer = new HybridSoftwareInstaller(winget, local);
        var item = new SoftwareItemConfig
        {
            Id = "7zip.7zip",
            Name = "7-Zip",
            Source = SoftwareSourceMode.Hybrid,
            WingetId = "7zip.7zip"
        };

        var settings = new ProfileSettings { PreferLocalInstaller = true };
        var ctx = new TaskExecutionContext("run-sw", DryRun: false, Path.GetTempPath(), settings);

        var result = await installer.InstallAsync(item, ctx);

        Assert.Equal(ExecutionOutcome.Succeeded, result.Outcome);
        Assert.Equal(1, local.InstallCalls);  // Tried local first
        Assert.Equal(1, winget.InstallCalls); // Fell back to winget
    }

    [Fact]
    public async Task ProfileLoader_LoadsAndValidatesDefaultTemplate()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"lrk-test-{Guid.NewGuid():N}.json");
        try
        {
            var profile = new SetupProfile
            {
                Name = "Test Laptop",
                Software = [new SoftwareItemConfig { Id = "Git.Git", Name = "Git", WingetId = "Git.Git" }],
                Tasks = [new TaskItemConfig { Id = "tweak.explorer.show-file-extensions", Enabled = true }]
            };

            await ProfileLoader.SaveToFileAsync(profile, tempFile);
            var loaded = await ProfileLoader.LoadFromFileAsync(tempFile);

            Assert.Equal("Test Laptop", loaded.Name);
            Assert.Single(loaded.Software);
            Assert.Single(loaded.Tasks);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private sealed class InMemoryRegistryService : IRegistryService
    {
        private readonly Dictionary<string, object> _store = new(StringComparer.OrdinalIgnoreCase);

        private static string Key(RegistryHiveKind hive, string path, string name) => $"{hive}\\{path}\\{name}";

        public bool ValueExists(RegistryHiveKind hive, string subKeyPath, string valueName) =>
            _store.ContainsKey(Key(hive, subKeyPath, valueName));

        public object? GetValue(RegistryHiveKind hive, string subKeyPath, string valueName) =>
            _store.TryGetValue(Key(hive, subKeyPath, valueName), out var val) ? val : null;

        public void SetValue(RegistryHiveKind hive, string subKeyPath, string valueName, object value, RegistryValueType valueType) =>
            _store[Key(hive, subKeyPath, valueName)] = value;

        public void DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName) =>
            _store.Remove(Key(hive, subKeyPath, valueName));
    }

    private sealed class InMemoryBackupStore : IBackupStore
    {
        private readonly Dictionary<string, RunBackupManifest> _runs = new(StringComparer.OrdinalIgnoreCase);

        public Task SaveRunBackupAsync(RunBackupManifest manifest, CancellationToken cancellationToken = default)
        {
            _runs[manifest.RunId] = manifest;
            return Task.CompletedTask;
        }

        public Task<RunBackupManifest?> LoadRunBackupAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_runs.TryGetValue(runId, out var m) ? m : null);

        public Task<IReadOnlyList<RunBackupSummary>> ListRunsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RunBackupSummary>>(
                _runs.Values.Select(m => new RunBackupSummary(m.RunId, m.CreatedAtUtc, m.ProfileName, m.Snapshots.Count)).ToList());
    }

    private sealed class FakeSoftwareProvider : ISoftwareProvider
    {
        private readonly bool _canHandle;
        private readonly bool _installed;
        private readonly bool _succeed;

        public FakeSoftwareProvider(string name, bool canHandle, bool installed, bool succeed)
        {
            ProviderName = name;
            _canHandle = canHandle;
            _installed = installed;
            _succeed = succeed;
        }

        public string ProviderName { get; }
        public int InstallCalls { get; private set; }

        public Task<bool> CanHandleAsync(SoftwareItemConfig item, TaskExecutionContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(_canHandle);

        public Task<bool> IsInstalledAsync(SoftwareItemConfig item, TaskExecutionContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(_installed);

        public Task<TaskExecutionResult> InstallAsync(SoftwareItemConfig item, TaskExecutionContext context, CancellationToken cancellationToken = default)
        {
            InstallCalls++;
            return Task.FromResult(new TaskExecutionResult(
                $"software.{item.Id}",
                item.Name,
                _succeed ? ExecutionOutcome.Succeeded : ExecutionOutcome.Failed,
                _succeed ? "ok" : "failed"));
        }
    }
}

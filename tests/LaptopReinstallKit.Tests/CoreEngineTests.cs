using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Services;
using LaptopReinstallKit.Modules;
using LaptopReinstallKit.Modules.BackupRestore;
using LaptopReinstallKit.Modules.LaptopPower;
using LaptopReinstallKit.Modules.PrivacyDebloat;
using LaptopReinstallKit.Modules.Software;
using LaptopReinstallKit.Modules.SystemTweaks;
using Xunit;

namespace LaptopReinstallKit.Tests;

public sealed class CoreEngineTests
{
    [Fact]
    public async Task RegistryTweak_FullLifecycle_CheckBackupApplyVerifyRevert()
    {
        var fakeRegistry = new InMemoryRegistryService();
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

        var tempBase = CreateTempDir();
        try
        {
            var ctx = new TaskExecutionContext("run-001", DryRun: false, tempBase, profile.Settings);

            var before = await task.CheckAsync(ctx);
            Assert.Equal(TaskCheckStatus.NotApplied, before.Status);

            var dryReport = await orchestrator.ExecuteProfileAsync(profile, ctx with { DryRun = true });
            Assert.Single(dryReport.Results);
            Assert.Equal(ExecutionOutcome.DryRunPlanned, dryReport.Results[0].Outcome);
            Assert.Equal(1, fakeRegistry.GetValue(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));

            var applyReport = await orchestrator.ExecuteProfileAsync(profile, ctx);
            Assert.Single(applyReport.Results);
            Assert.Equal(ExecutionOutcome.Succeeded, applyReport.Results[0].Outcome);
            Assert.Equal(0, fakeRegistry.GetValue(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));
            Assert.NotNull(applyReport.LogFilePath);
            Assert.True(File.Exists(applyReport.LogFilePath));

            var secondRun = await orchestrator.ExecuteProfileAsync(profile, ctx with { RunId = "run-002" });
            Assert.Equal(ExecutionOutcome.Skipped, secondRun.Results[0].Outcome);

            var revertResults = await orchestrator.RevertRunAsync("run-001", ctx);
            Assert.Single(revertResults);
            Assert.Equal(ExecutionOutcome.Reverted, revertResults[0].Outcome);
            Assert.Equal(1, fakeRegistry.GetValue(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));
        }
        finally
        {
            Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public async Task ClassicContextMenu_CreatesAndRevertsSubKeyTree()
    {
        var reg = new InMemoryRegistryService();
        var task = new ClassicContextMenuTask(reg);
        var ctx = new TaskExecutionContext("run-ctx", false, Path.GetTempPath(), new ProfileSettings());

        Assert.Equal(TaskCheckStatus.NotApplied, (await task.CheckAsync(ctx)).Status);
        var snap = await task.BackupAsync(ctx);
        Assert.NotNull(snap);

        var apply = await task.ApplyAsync(ctx);
        Assert.Equal(ExecutionOutcome.Succeeded, apply.Outcome);
        Assert.Equal(TaskCheckStatus.Applied, (await task.CheckAsync(ctx)).Status);

        var revert = await task.RevertAsync(ctx, snap!);
        Assert.Equal(ExecutionOutcome.Reverted, revert.Outcome);
        Assert.Equal(TaskCheckStatus.NotApplied, (await task.CheckAsync(ctx)).Status);
    }

    [Fact]
    public void RemoveBloatwareApps_NeverAllowsProtectedStoreOrCoreApps()
    {
        var parameters = new Dictionary<string, string>
        {
            ["packages"] = "Microsoft.WindowsStore,Microsoft.DesktopAppInstaller,Microsoft.WindowsTerminal,Clipchamp.Clipchamp,Microsoft.BingNews"
        };

        var safeList = RemoveBloatwareAppsTask.ResolveSafeTargetList(parameters);

        Assert.DoesNotContain(safeList, p => p.Contains("Store", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(safeList, p => p.Contains("AppInstaller", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(safeList, p => p.Contains("WindowsTerminal", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Clipchamp.Clipchamp", safeList);
        Assert.Contains("Microsoft.BingNews", safeList);
    }

    [Fact]
    public async Task HybridSoftwareInstaller_RespectsPreferLocalAndFallback_AndCustomInstallRoot()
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

        var settings = new ProfileSettings
        {
            InstallStrategy = GlobalInstallStrategy.PreferLocal,
            CustomInstallRoot = @"D:\Apps"
        };
        var ctx = new TaskExecutionContext("run-sw", DryRun: false, Path.GetTempPath(), settings);

        var result = await installer.InstallAsync(item, ctx);
        Assert.Equal(ExecutionOutcome.Succeeded, result.Outcome);
        Assert.Equal(1, local.InstallCalls);
        Assert.Equal(1, winget.InstallCalls);

        var locArg = WingetSoftwareProvider.BuildLocationArg(item, ctx);
        Assert.Contains(@"--location ""D:\Apps\7zip.7zip""", locArg);
    }

    [Fact]
    public void MigrationBackup_PathMergeDeduplicatesWithoutOverwritingExisting()
    {
        var existing = new[] { @"C:\Windows\System32", @"C:\Tools\Git\cmd\" };
        var incoming = new[] { @"C:\Tools\Git\cmd", @"D:\Dev\Python", @"C:\Windows\System32" };

        var merged = MigrationBackupService.MergePathEntries(existing, incoming);

        Assert.Equal(3, merged.Count);
        Assert.Equal(@"C:\Windows\System32", merged[0]);
        Assert.Equal(@"C:\Tools\Git\cmd\", merged[1]);
        Assert.Equal(@"D:\Dev\Python", merged[2]);
    }

    [Fact]
    public async Task MigrationBackup_PersonalConfigRoundTrip_ExportsAndRestoresWithBak()
    {
        var tempBase = CreateTempDir();
        try
        {
            var srcFile = Path.Combine(tempBase, "sample.gitconfig");
            await File.WriteAllTextAsync(srcFile, "[user]\nname = original");

            var backupDir = Path.Combine(tempBase, "backup-out");
            var svc = new MigrationBackupService(new FakeProcessRunner());
            var mappings = new List<PersonalConfigMapping>
            {
                new() { Name = "GitConfig", SourcePath = srcFile, IsDirectory = false, Enabled = true }
            };

            var exportRes = await svc.ExportPersonalConfigsAsync(mappings, backupDir, dryRun: false);
            Assert.True(exportRes.Succeeded);

            // Simulate fresh OS with different file content
            await File.WriteAllTextAsync(srcFile, "[user]\nname = fresh");

            var restoreRes = await svc.RestorePersonalConfigsAsync(backupDir, dryRun: false);
            Assert.True(restoreRes.Succeeded);
            Assert.Contains("original", await File.ReadAllTextAsync(srcFile));
            Assert.True(File.Exists(srcFile + ".pre-restore.bak"));
        }
        finally
        {
            Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public void ModuleRegistry_AllBuiltInTasksHaveUniqueIdsAndValidMetadata()
    {
        var tasks = ModuleRegistry.CreateBuiltInTasks(new InMemoryRegistryService(), new FakeProcessRunner());
        Assert.True(tasks.Count >= 25);

        var distinctIds = tasks.Select(t => t.Metadata.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Assert.Equal(tasks.Count, distinctIds);
        Assert.All(tasks, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Metadata.Name));
            Assert.False(string.IsNullOrWhiteSpace(t.Metadata.Description));
        });
    }

    [Fact]
    public async Task Orchestrator_RestorePointAndOnlyIdsRetryWorkAsExpected()
    {
        var reg = new InMemoryRegistryService();
        var taskA = new ShowFileExtensionsTask(reg);
        var taskB = new ShowHiddenFilesTask(reg);
        var rp = new FakeRestorePointService();
        var orch = new TaskOrchestrator([taskA, taskB], new InMemoryBackupStore(), restorePointService: rp);

        var profile = new SetupProfile
        {
            Name = "RetryTest",
            Settings = new ProfileSettings { CreateRestorePointBeforeApply = true },
            Tasks =
            [
                new TaskItemConfig { Id = taskA.Metadata.Id, Enabled = true },
                new TaskItemConfig { Id = taskB.Metadata.Id, Enabled = true }
            ]
        };

        var tempBase = CreateTempDir();
        try
        {
            var ctx = new TaskExecutionContext("run-only", DryRun: false, tempBase, profile.Settings);
            var onlySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { taskB.Metadata.Id };

            var report = await orch.ExecuteProfileAsync(profile, ctx, onlySet);

            Assert.Equal(1, rp.Calls);
            Assert.Single(report.Results);
            Assert.Equal(taskB.Metadata.Id, report.Results[0].TaskId);
        }
        finally
        {
            Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public async Task PresetProfiles_AllLoadAndReferenceValidBuiltInTaskIds()
    {
        var repoRoot = FindRepoRoot();
        var profilesDir = Path.Combine(repoRoot, "profiles");
        Assert.True(Directory.Exists(profilesDir));

        var knownIds = ModuleRegistry
            .CreateBuiltInTasks(new InMemoryRegistryService(), new FakeProcessRunner())
            .Select(t => t.Metadata.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var files = Directory.GetFiles(profilesDir, "*.json");
        Assert.True(files.Length >= 3);

        foreach (var file in files)
        {
            var profile = await ProfileLoader.LoadFromFileAsync(file);
            Assert.False(string.IsNullOrWhiteSpace(profile.Name));
            foreach (var task in profile.Tasks)
            {
                Assert.Contains(task.Id, knownIds);
            }
        }
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lrk-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "profiles")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing 'profiles' directory.");
    }

    private sealed class InMemoryRegistryService : IRegistryService
    {
        private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, object> _values = new(StringComparer.OrdinalIgnoreCase);

        private static string SubKeyId(RegistryHiveKind hive, string path) => $"{hive}\\{path}";
        private static string ValueId(RegistryHiveKind hive, string path, string name) => $"{hive}\\{path}::{name}";

        public bool SubKeyExists(RegistryHiveKind hive, string subKeyPath) => _keys.Contains(SubKeyId(hive, subKeyPath));

        public void CreateSubKey(RegistryHiveKind hive, string subKeyPath)
        {
            var parts = subKeyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            var acc = string.Empty;
            foreach (var part in parts)
            {
                acc = string.IsNullOrEmpty(acc) ? part : $"{acc}\\{part}";
                _keys.Add(SubKeyId(hive, acc));
            }
        }

        public void DeleteSubKeyTree(RegistryHiveKind hive, string subKeyPath)
        {
            var prefix = SubKeyId(hive, subKeyPath);
            _keys.RemoveWhere(k => k.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                || k.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase));

            var valKeys = _values.Keys
                .Where(k => k.StartsWith(prefix + "::", StringComparison.OrdinalIgnoreCase)
                    || k.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var vk in valKeys)
            {
                _values.Remove(vk);
            }
        }

        public bool ValueExists(RegistryHiveKind hive, string subKeyPath, string valueName) =>
            _values.ContainsKey(ValueId(hive, subKeyPath, valueName));

        public object? GetValue(RegistryHiveKind hive, string subKeyPath, string valueName) =>
            _values.TryGetValue(ValueId(hive, subKeyPath, valueName), out var val) ? val : null;

        public void SetValue(RegistryHiveKind hive, string subKeyPath, string valueName, object value, RegistryValueType valueType)
        {
            CreateSubKey(hive, subKeyPath);
            _values[ValueId(hive, subKeyPath, valueName)] = value;
        }

        public void DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName) =>
            _values.Remove(ValueId(hive, subKeyPath, valueName));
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

    private sealed class FakeProcessRunner : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(
            string fileName,
            string arguments,
            string? workingDirectory = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProcessRunResult(0, string.Empty, string.Empty));
    }

    private sealed class FakeRestorePointService : ISystemRestorePointService
    {
        public int Calls { get; private set; }

        public Task<(bool Succeeded, string Message)> TryCreateRestorePointAsync(
            string description,
            bool dryRun,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult((true, "ok"));
        }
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

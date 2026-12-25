using System.Diagnostics;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Core.Services;

public sealed record TaskScanReportItem(
    TaskMetadata Metadata,
    TaskCheckResult CheckResult,
    bool EnabledInProfile);

public sealed record BatchExecutionReport(
    string RunId,
    bool DryRun,
    string ProfileName,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<TaskExecutionResult> Results);

public sealed class TaskOrchestrator
{
    private readonly Dictionary<string, ISetupTask> _tasks;
    private readonly IBackupStore _backupStore;
    private readonly HybridSoftwareInstaller? _softwareInstaller;

    public TaskOrchestrator(
        IEnumerable<ISetupTask> tasks,
        IBackupStore backupStore,
        HybridSoftwareInstaller? softwareInstaller = null)
    {
        _tasks = tasks.ToDictionary(t => t.Metadata.Id, StringComparer.OrdinalIgnoreCase);
        _backupStore = backupStore;
        _softwareInstaller = softwareInstaller;
    }

    public IReadOnlyCollection<ISetupTask> RegisteredTasks => _tasks.Values;

    public bool TryGetTask(string taskId, out ISetupTask? task) => _tasks.TryGetValue(taskId, out task);

    public async Task<IReadOnlyList<TaskScanReportItem>> ScanAllAsync(
        SetupProfile? profile,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var enabledMap = profile?.Tasks.ToDictionary(t => t.Id, t => t.Enabled, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        var items = new List<TaskScanReportItem>();
        foreach (var task in _tasks.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TaskCheckResult check;
            try
            {
                check = await task.CheckAsync(context, cancellationToken);
            }
            catch (Exception ex)
            {
                check = new TaskCheckResult(TaskCheckStatus.Error, $"检测异常: {ex.Message}");
            }

            var enabled = enabledMap.TryGetValue(task.Metadata.Id, out var isEnabled) && isEnabled;
            items.Add(new TaskScanReportItem(task.Metadata, check, enabled));
        }

        return items;
    }

    public async Task<BatchExecutionReport> ExecuteProfileAsync(
        SetupProfile profile,
        TaskExecutionContext baseContext,
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var results = new List<TaskExecutionResult>();
        var snapshots = new List<TaskBackupSnapshot>();

        baseContext.WriteLog($"=== 开始执行方案：{profile.Name} | RunId={baseContext.RunId} | DryRun={baseContext.DryRun} ===");

        if (_softwareInstaller is not null)
        {
            foreach (var sw in profile.Software.Where(s => s.Enabled))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var swWatch = Stopwatch.StartNew();
                var swResult = await _softwareInstaller.InstallAsync(sw, baseContext, cancellationToken);
                swWatch.Stop();
                results.Add(swResult with { Duration = swWatch.Elapsed });

                if (swResult.Outcome == ExecutionOutcome.Failed && profile.Settings.StopOnError)
                {
                    baseContext.WriteLog("已启用 StopOnError，终止后续执行。");
                    break;
                }
            }
        }

        foreach (var taskCfg in profile.Tasks.Where(t => t.Enabled))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_tasks.TryGetValue(taskCfg.Id, out var task))
            {
                results.Add(new TaskExecutionResult(
                    taskCfg.Id,
                    taskCfg.Id,
                    ExecutionOutcome.Failed,
                    $"未找到已注册的任务 ID: {taskCfg.Id}"));
                if (profile.Settings.StopOnError)
                {
                    break;
                }

                continue;
            }

            var taskContext = baseContext with { Parameters = taskCfg.Parameters };
            var watch = Stopwatch.StartNew();

            try
            {
                var check = await task.CheckAsync(taskContext, cancellationToken);
                if (check.Status == TaskCheckStatus.Applied)
                {
                    watch.Stop();
                    taskContext.WriteLog($"[{task.Metadata.Name}] 已处于目标状态，跳过。");
                    results.Add(new TaskExecutionResult(
                        task.Metadata.Id,
                        task.Metadata.Name,
                        ExecutionOutcome.Skipped,
                        "当前已生效，跳过重复执行",
                        Duration: watch.Elapsed));
                    continue;
                }

                TaskBackupSnapshot? snapshot = null;
                if (!taskContext.DryRun && task.Metadata.SupportsRevert)
                {
                    snapshot = await task.BackupAsync(taskContext, cancellationToken);
                    if (snapshot is not null)
                    {
                        snapshots.Add(snapshot);
                    }
                }

                var execResult = await task.ApplyAsync(taskContext, cancellationToken);
                watch.Stop();
                results.Add(execResult with { Snapshot = snapshot, Duration = watch.Elapsed });

                if (execResult.Outcome == ExecutionOutcome.Failed && profile.Settings.StopOnError)
                {
                    taskContext.WriteLog("已启用 StopOnError，终止后续任务。");
                    break;
                }
            }
            catch (Exception ex)
            {
                watch.Stop();
                taskContext.WriteLog($"[{task.Metadata.Name}] 执行异常: {ex.Message}");
                results.Add(new TaskExecutionResult(
                    task.Metadata.Id,
                    task.Metadata.Name,
                    ExecutionOutcome.Failed,
                    $"执行异常: {ex.Message}",
                    Duration: watch.Elapsed));

                if (profile.Settings.StopOnError)
                {
                    break;
                }
            }
        }

        if (!baseContext.DryRun && snapshots.Count > 0)
        {
            var manifest = new RunBackupManifest(
                baseContext.RunId,
                startedAt,
                profile.Name,
                snapshots);
            await _backupStore.SaveRunBackupAsync(manifest, cancellationToken);
            baseContext.WriteLog($"已保存回滚快照：{snapshots.Count} 项（RunId={baseContext.RunId}）");
        }

        var completedAt = DateTimeOffset.UtcNow;
        baseContext.WriteLog($"=== 执行结束：共 {results.Count} 项，耗时 {(completedAt - startedAt).TotalSeconds:F2}s ===");

        return new BatchExecutionReport(
            baseContext.RunId,
            baseContext.DryRun,
            profile.Name,
            startedAt,
            completedAt,
            results);
    }

    public async Task<IReadOnlyList<TaskExecutionResult>> RevertRunAsync(
        string runId,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var manifest = await _backupStore.LoadRunBackupAsync(runId, cancellationToken)
            ?? throw new FileNotFoundException($"未找到 RunId={runId} 的回滚快照。");

        var results = new List<TaskExecutionResult>();
        // Reverse order for safe rollback
        for (var i = manifest.Snapshots.Count - 1; i >= 0; i--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = manifest.Snapshots[i];

            if (!_tasks.TryGetValue(snapshot.TaskId, out var task))
            {
                results.Add(new TaskExecutionResult(
                    snapshot.TaskId,
                    snapshot.TaskId,
                    ExecutionOutcome.Failed,
                    $"无法回滚：未找到任务 {snapshot.TaskId}"));
                continue;
            }

            var revertResult = await task.RevertAsync(context, snapshot, cancellationToken);
            results.Add(revertResult);
        }

        return results;
    }
}

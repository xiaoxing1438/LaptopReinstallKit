using System.Diagnostics;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Core.Services;

public sealed record TaskScanReportItem(
    TaskMetadata Metadata,
    TaskCheckResult CheckResult,
    bool EnabledInProfile);

public sealed record SoftwareScanReportItem(
    SoftwareItemConfig Config,
    bool IsInstalled,
    bool HasLocalInstaller);

public sealed record BatchExecutionReport(
    string RunId,
    bool DryRun,
    string ProfileName,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<TaskExecutionResult> Results,
    string? LogFilePath = null)
{
    public IReadOnlyList<TaskExecutionResult> FailedResults =>
        Results.Where(r => r.Outcome == ExecutionOutcome.Failed).ToList();
}

public sealed class TaskOrchestrator
{
    private readonly Dictionary<string, ISetupTask> _tasks;
    private readonly IBackupStore _backupStore;
    private readonly HybridSoftwareInstaller? _softwareInstaller;
    private readonly ISystemRestorePointService? _restorePointService;

    public TaskOrchestrator(
        IEnumerable<ISetupTask> tasks,
        IBackupStore backupStore,
        HybridSoftwareInstaller? softwareInstaller = null,
        ISystemRestorePointService? restorePointService = null)
    {
        _tasks = tasks.ToDictionary(t => t.Metadata.Id, StringComparer.OrdinalIgnoreCase);
        _backupStore = backupStore;
        _softwareInstaller = softwareInstaller;
        _restorePointService = restorePointService;
    }

    public IReadOnlyCollection<ISetupTask> RegisteredTasks => _tasks.Values;
    public IBackupStore BackupStore => _backupStore;

    public bool TryGetTask(string taskId, out ISetupTask? task) => _tasks.TryGetValue(taskId, out task);

    public async Task<IReadOnlyList<TaskScanReportItem>> ScanAllAsync(
        SetupProfile? profile,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var enabledMap = profile?.Tasks.ToDictionary(t => t.Id, t => t.Enabled, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        var paramMap = profile?.Tasks.ToDictionary(t => t.Id, t => t.Parameters, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, Dictionary<string, string>?>(StringComparer.OrdinalIgnoreCase);

        var items = new List<TaskScanReportItem>();
        foreach (var task in _tasks.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TaskCheckResult check;
            try
            {
                paramMap.TryGetValue(task.Metadata.Id, out var taskParams);
                var taskCtx = context with { Parameters = taskParams };
                check = await task.CheckAsync(taskCtx, cancellationToken);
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

    public async Task<IReadOnlyList<SoftwareScanReportItem>> ScanSoftwareAsync(
        SetupProfile profile,
        TaskExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var results = new List<SoftwareScanReportItem>();
        var localDir = Path.IsPathRooted(profile.Settings.LocalInstallerDirectory)
            ? profile.Settings.LocalInstallerDirectory
            : Path.GetFullPath(Path.Combine(context.BaseDirectory, profile.Settings.LocalInstallerDirectory));

        foreach (var sw in profile.Software)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hasLocal = sw.LocalInstaller is not null
                && !string.IsNullOrWhiteSpace(sw.LocalInstaller.FileName)
                && File.Exists(Path.Combine(localDir, sw.LocalInstaller.FileName));

            var isInstalled = _softwareInstaller is not null
                && await _softwareInstaller.IsInstalledAsync(sw, context, cancellationToken);

            results.Add(new SoftwareScanReportItem(sw, isInstalled, hasLocal));
        }

        return results;
    }

    public async Task<BatchExecutionReport> ExecuteProfileAsync(
        SetupProfile profile,
        TaskExecutionContext baseContext,
        ISet<string>? onlyIds = null,
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var results = new List<TaskExecutionResult>();
        var snapshots = new List<TaskBackupSnapshot>();

        using var auditLogger = new FileAuditLogger(
            Path.Combine(baseContext.BaseDirectory, "logs"),
            baseContext.RunId,
            baseContext.Log);

        var loggedContext = baseContext with { Log = auditLogger.Write };
        loggedContext.WriteLog($"=== 开始执行方案：{profile.Name} | RunId={loggedContext.RunId} | DryRun={loggedContext.DryRun} ===");
        loggedContext.WriteLog($"审计日志路径：{auditLogger.LogFilePath}");

        var enabledTasks = profile.Tasks
            .Where(t => t.Enabled && (onlyIds is null || onlyIds.Contains(t.Id)))
            .ToList();

        var enabledSoftware = profile.Software
            .Where(s => s.Enabled && (onlyIds is null || onlyIds.Contains($"software.{s.Id}") || onlyIds.Contains(s.Id)))
            .ToList();

        if (profile.Settings.CreateRestorePointBeforeApply
            && _restorePointService is not null
            && enabledTasks.Count > 0)
        {
            var rpDesc = $"LaptopReinstallKit_{loggedContext.RunId}";
            var (rpOk, rpMsg) = await _restorePointService.TryCreateRestorePointAsync(
                rpDesc,
                loggedContext.DryRun,
                cancellationToken);
            loggedContext.WriteLog($"[系统还原点] {(rpOk ? "完成" : "跳过/提示")}：{rpMsg}");
        }

        var stoppedByError = false;
        if (_softwareInstaller is not null)
        {
            foreach (var sw in enabledSoftware)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var swWatch = Stopwatch.StartNew();
                var swResult = await _softwareInstaller.InstallAsync(sw, loggedContext, cancellationToken);
                swWatch.Stop();
                results.Add(swResult with { Duration = swWatch.Elapsed });

                if (swResult.Outcome == ExecutionOutcome.Failed && profile.Settings.StopOnError)
                {
                    loggedContext.WriteLog("已启用 StopOnError，终止后续执行。");
                    stoppedByError = true;
                    break;
                }
            }
        }

        if (!stoppedByError)
        {
            foreach (var taskCfg in enabledTasks)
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

                var taskContext = loggedContext with { Parameters = taskCfg.Parameters };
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
        }

        if (!loggedContext.DryRun && snapshots.Count > 0)
        {
            var manifest = new RunBackupManifest(
                loggedContext.RunId,
                startedAt,
                profile.Name,
                snapshots);
            await _backupStore.SaveRunBackupAsync(manifest, cancellationToken);
            loggedContext.WriteLog($"已保存回滚快照：{snapshots.Count} 项（RunId={loggedContext.RunId}）");
        }

        var completedAt = DateTimeOffset.UtcNow;
        loggedContext.WriteLog($"=== 执行结束：共 {results.Count} 项，失败 {results.Count(r => r.Outcome == ExecutionOutcome.Failed)} 项，耗时 {(completedAt - startedAt).TotalSeconds:F2}s ===");

        return new BatchExecutionReport(
            loggedContext.RunId,
            loggedContext.DryRun,
            profile.Name,
            startedAt,
            completedAt,
            results,
            auditLogger.LogFilePath);
    }

    public async Task<IReadOnlyList<TaskExecutionResult>> RevertRunAsync(
        string runId,
        TaskExecutionContext context,
        string? onlyTaskId = null,
        CancellationToken cancellationToken = default)
    {
        var manifest = await _backupStore.LoadRunBackupAsync(runId, cancellationToken)
            ?? throw new FileNotFoundException($"未找到 RunId={runId} 的回滚快照。");

        var results = new List<TaskExecutionResult>();
        for (var i = manifest.Snapshots.Count - 1; i >= 0; i--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = manifest.Snapshots[i];

            if (!string.IsNullOrWhiteSpace(onlyTaskId)
                && !snapshot.TaskId.Equals(onlyTaskId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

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

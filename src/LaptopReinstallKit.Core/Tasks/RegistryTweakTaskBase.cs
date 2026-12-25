using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Core.Tasks;

public sealed record RegistryEntrySpec(
    RegistryHiveKind Hive,
    string SubKeyPath,
    string ValueName,
    object DesiredValue,
    RegistryValueType ValueType);

public abstract class RegistryTweakTaskBase : ISetupTask
{
    private readonly IRegistryService _registry;

    protected RegistryTweakTaskBase(IRegistryService registry)
    {
        _registry = registry;
    }

    public abstract TaskMetadata Metadata { get; }

    protected abstract IReadOnlyList<RegistryEntrySpec> Entries { get; }

    public Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var matched = 0;
        var currentSummaries = new List<string>();
        var desiredSummaries = new List<string>();

        foreach (var entry in Entries)
        {
            var current = _registry.GetValue(entry.Hive, entry.SubKeyPath, entry.ValueName);
            currentSummaries.Add($"{entry.ValueName}={current ?? "<未设置>"}");
            desiredSummaries.Add($"{entry.ValueName}={entry.DesiredValue}");

            if (ValuesEqual(current, entry.DesiredValue, entry.ValueType))
            {
                matched++;
            }
        }

        var status = matched == Entries.Count
            ? TaskCheckStatus.Applied
            : matched == 0
                ? TaskCheckStatus.NotApplied
                : TaskCheckStatus.PartiallyApplied;

        var summary = status switch
        {
            TaskCheckStatus.Applied => "已生效",
            TaskCheckStatus.NotApplied => "未应用",
            TaskCheckStatus.PartiallyApplied => $"部分生效 ({matched}/{Entries.Count})",
            _ => "未知状态"
        };

        return Task.FromResult(new TaskCheckResult(
            status,
            summary,
            string.Join("; ", currentSummaries),
            string.Join("; ", desiredSummaries)));
    }

    public Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, string?>();

        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            var exists = _registry.ValueExists(entry.Hive, entry.SubKeyPath, entry.ValueName);
            data[$"entry.{i}.exists"] = exists ? "true" : "false";
            data[$"entry.{i}.value"] = exists
                ? Convert.ToString(_registry.GetValue(entry.Hive, entry.SubKeyPath, entry.ValueName))
                : null;
        }

        return Task.FromResult<TaskBackupSnapshot?>(new TaskBackupSnapshot(
            Metadata.Id,
            DateTimeOffset.UtcNow,
            data));
    }

    public async Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default)
    {
        if (context.DryRun)
        {
            foreach (var entry in Entries)
            {
                context.WriteLog($"[Dry-Run] 将设置注册表 {entry.Hive}\\{entry.SubKeyPath}\\{entry.ValueName} = {entry.DesiredValue} ({entry.ValueType})");
            }

            return new TaskExecutionResult(
                Metadata.Id,
                Metadata.Name,
                ExecutionOutcome.DryRunPlanned,
                $"演练计划：将更新 {Entries.Count} 项注册表键值");
        }

        foreach (var entry in Entries)
        {
            _registry.SetValue(entry.Hive, entry.SubKeyPath, entry.ValueName, entry.DesiredValue, entry.ValueType);
            context.WriteLog($"已设置注册表 {entry.Hive}\\{entry.SubKeyPath}\\{entry.ValueName} = {entry.DesiredValue}");
        }

        var verify = await CheckAsync(context, cancellationToken);
        var outcome = verify.Status == TaskCheckStatus.Applied
            ? ExecutionOutcome.Succeeded
            : ExecutionOutcome.Failed;

        return new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            outcome,
            outcome == ExecutionOutcome.Succeeded ? "已应用并校验通过" : $"应用后校验未通过：{verify.Summary}");
    }

    public Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            var existed = snapshot.Data.TryGetValue($"entry.{i}.exists", out var existsRaw) && existsRaw == "true";

            if (!existed)
            {
                if (context.DryRun)
                {
                    context.WriteLog($"[Dry-Run] 将删除注册表值 {entry.Hive}\\{entry.SubKeyPath}\\{entry.ValueName}");
                }
                else
                {
                    _registry.DeleteValue(entry.Hive, entry.SubKeyPath, entry.ValueName);
                    context.WriteLog($"已删除回滚项 {entry.Hive}\\{entry.SubKeyPath}\\{entry.ValueName}");
                }

                continue;
            }

            snapshot.Data.TryGetValue($"entry.{i}.value", out var rawVal);
            var restoredValue = ConvertFromString(rawVal, entry.ValueType);

            if (context.DryRun)
            {
                context.WriteLog($"[Dry-Run] 将恢复注册表 {entry.Hive}\\{entry.SubKeyPath}\\{entry.ValueName} = {restoredValue}");
            }
            else if (restoredValue is not null)
            {
                _registry.SetValue(entry.Hive, entry.SubKeyPath, entry.ValueName, restoredValue, entry.ValueType);
                context.WriteLog($"已恢复注册表 {entry.Hive}\\{entry.SubKeyPath}\\{entry.ValueName} = {restoredValue}");
            }
        }

        return Task.FromResult(new TaskExecutionResult(
            Metadata.Id,
            Metadata.Name,
            context.DryRun ? ExecutionOutcome.DryRunPlanned : ExecutionOutcome.Reverted,
            context.DryRun ? "演练回滚计划完成" : "已按快照恢复原始注册表值"));
    }

    private static bool ValuesEqual(object? current, object desired, RegistryValueType valueType)
    {
        if (current is null)
        {
            return false;
        }

        return valueType switch
        {
            RegistryValueType.DWord => Convert.ToInt32(current) == Convert.ToInt32(desired),
            RegistryValueType.QWord => Convert.ToInt64(current) == Convert.ToInt64(desired),
            _ => string.Equals(Convert.ToString(current), Convert.ToString(desired), StringComparison.OrdinalIgnoreCase)
        };
    }

    private static object? ConvertFromString(string? raw, RegistryValueType valueType)
    {
        if (raw is null)
        {
            return null;
        }

        return valueType switch
        {
            RegistryValueType.DWord => int.Parse(raw),
            RegistryValueType.QWord => long.Parse(raw),
            _ => raw
        };
    }
}

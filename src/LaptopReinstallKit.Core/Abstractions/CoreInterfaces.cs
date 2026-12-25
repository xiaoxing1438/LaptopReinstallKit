using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Core.Abstractions;

public interface ISetupTask
{
    TaskMetadata Metadata { get; }

    Task<TaskCheckResult> CheckAsync(TaskExecutionContext context, CancellationToken cancellationToken = default);

    Task<TaskBackupSnapshot?> BackupAsync(TaskExecutionContext context, CancellationToken cancellationToken = default);

    Task<TaskExecutionResult> ApplyAsync(TaskExecutionContext context, CancellationToken cancellationToken = default);

    Task<TaskExecutionResult> RevertAsync(
        TaskExecutionContext context,
        TaskBackupSnapshot snapshot,
        CancellationToken cancellationToken = default);
}

public sealed record TaskExecutionContext(
    string RunId,
    bool DryRun,
    string BaseDirectory,
    ProfileSettings Settings,
    IReadOnlyDictionary<string, string>? Parameters = null,
    Action<string>? Log = null)
{
    public void WriteLog(string message)
    {
        Log?.Invoke(message);
    }
}

public interface IProcessRunner
{
    Task<ProcessRunResult> RunAsync(
        string fileName,
        string arguments,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default);
}

public sealed record ProcessRunResult(
    int ExitCode,
    string StandardOutput,
    string StandardError)
{
    public bool IsSuccess => ExitCode == 0;
}

public enum RegistryHiveKind
{
    CurrentUser,
    LocalMachine
}

public enum RegistryValueType
{
    String,
    ExpandString,
    DWord,
    QWord
}

public interface IRegistryService
{
    bool SubKeyExists(RegistryHiveKind hive, string subKeyPath);
    void CreateSubKey(RegistryHiveKind hive, string subKeyPath);
    void DeleteSubKeyTree(RegistryHiveKind hive, string subKeyPath);

    bool ValueExists(RegistryHiveKind hive, string subKeyPath, string valueName);
    object? GetValue(RegistryHiveKind hive, string subKeyPath, string valueName);
    void SetValue(RegistryHiveKind hive, string subKeyPath, string valueName, object value, RegistryValueType valueType);
    void DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName);
}

public interface ISoftwareProvider
{
    string ProviderName { get; }
    Task<bool> CanHandleAsync(SoftwareItemConfig item, TaskExecutionContext context, CancellationToken cancellationToken = default);
    Task<bool> IsInstalledAsync(SoftwareItemConfig item, TaskExecutionContext context, CancellationToken cancellationToken = default);
    Task<TaskExecutionResult> InstallAsync(SoftwareItemConfig item, TaskExecutionContext context, CancellationToken cancellationToken = default);
}

public interface ISystemRestorePointService
{
    Task<(bool Succeeded, string Message)> TryCreateRestorePointAsync(
        string description,
        bool dryRun,
        CancellationToken cancellationToken = default);
}

public interface IBackupStore
{
    Task SaveRunBackupAsync(RunBackupManifest manifest, CancellationToken cancellationToken = default);
    Task<RunBackupManifest?> LoadRunBackupAsync(string runId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RunBackupSummary>> ListRunsAsync(CancellationToken cancellationToken = default);
}

public sealed record RunBackupManifest(
    string RunId,
    DateTimeOffset CreatedAtUtc,
    string ProfileName,
    List<TaskBackupSnapshot> Snapshots);

public sealed record RunBackupSummary(
    string RunId,
    DateTimeOffset CreatedAtUtc,
    string ProfileName,
    int SnapshotCount);

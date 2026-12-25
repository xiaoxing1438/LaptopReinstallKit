namespace LaptopReinstallKit.Core.Models;

public enum TaskCategory
{
    Software,
    SystemTweak,
    PrivacyDebloat,
    LaptopPower,
    BackupRestore
}

public enum RiskLevel
{
    Safe,
    Moderate,
    Advanced
}

public enum TaskCheckStatus
{
    Unknown,
    NotApplied,
    Applied,
    PartiallyApplied,
    NotApplicable,
    Error
}

public enum ExecutionOutcome
{
    Succeeded,
    Skipped,
    DryRunPlanned,
    Failed,
    Reverted
}

public sealed record TaskMetadata(
    string Id,
    string Name,
    string Description,
    TaskCategory Category,
    RiskLevel RiskLevel = RiskLevel.Safe,
    bool RequiresAdmin = false,
    bool RequiresReboot = false,
    bool SupportsRevert = true,
    string? DocumentationNote = null);

public sealed record TaskCheckResult(
    TaskCheckStatus Status,
    string Summary,
    string? CurrentValue = null,
    string? DesiredValue = null);

public sealed record TaskBackupSnapshot(
    string TaskId,
    DateTimeOffset CapturedAtUtc,
    Dictionary<string, string?> Data);

public sealed record TaskExecutionResult(
    string TaskId,
    string TaskName,
    ExecutionOutcome Outcome,
    string Message,
    TaskBackupSnapshot? Snapshot = null,
    TimeSpan Duration = default);

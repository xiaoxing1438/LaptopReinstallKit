using System.Text.Json.Serialization;

namespace LaptopReinstallKit.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoftwareSourceMode
{
    Hybrid,
    Winget,
    Local
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GlobalInstallStrategy
{
    PreferWinget,
    PreferLocal,
    LocalOnly
}

public sealed class SetupProfile
{
    public string SchemaVersion { get; set; } = "1.1";
    public string Name { get; set; } = "Unnamed Profile";
    public string Description { get; set; } = string.Empty;
    public ProfileSettings Settings { get; set; } = new();
    public List<SoftwareItemConfig> Software { get; set; } = [];
    public List<TaskItemConfig> Tasks { get; set; } = [];
    public BackupConfig Backup { get; set; } = new();
}

public sealed class ProfileSettings
{
    public bool CreateRestorePointBeforeApply { get; set; } = true;
    public bool PreferLocalInstaller { get; set; }
    public GlobalInstallStrategy InstallStrategy { get; set; } = GlobalInstallStrategy.PreferWinget;
    public string LocalInstallerDirectory { get; set; } = "./installers";
    public string? CustomInstallRoot { get; set; }
    public bool StopOnError { get; set; }
}

public sealed class SoftwareItemConfig
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "未分类";
    public bool Enabled { get; set; } = true;
    public SoftwareSourceMode Source { get; set; } = SoftwareSourceMode.Hybrid;
    public string? WingetId { get; set; }
    public string? CustomInstallSubFolder { get; set; }
    public LocalInstallerConfig? LocalInstaller { get; set; }
}

public sealed class LocalInstallerConfig
{
    public string FileName { get; set; } = string.Empty;
    public string SilentArgs { get; set; } = "/S";
    public string? ExpectedSha256 { get; set; }
}

public sealed class TaskItemConfig
{
    public string Id { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public Dictionary<string, string>? Parameters { get; set; }
}

public sealed class BackupConfig
{
    public string BackupDirectory { get; set; } = "./migration-backup";
    public bool IncludeDrivers { get; set; } = true;
    public bool IncludeWifiProfiles { get; set; } = true;
    public bool IncludeEnvironmentVariables { get; set; } = true;
    public bool IncludePersonalConfigs { get; set; } = true;
    public List<PersonalConfigMapping> PersonalConfigs { get; set; } =
    [
        new() { Name = "Git 全局配置", SourcePath = @"%USERPROFILE%\.gitconfig", IsDirectory = false },
        new() { Name = "SSH 密钥与配置", SourcePath = @"%USERPROFILE%\.ssh", IsDirectory = true },
        new() { Name = "VS Code 用户配置", SourcePath = @"%APPDATA%\Code\User\settings.json", IsDirectory = false },
        new() { Name = "PowerShell 配置文件", SourcePath = @"%USERPROFILE%\Documents\WindowsPowerShell", IsDirectory = true }
    ];
}

public sealed class PersonalConfigMapping
{
    public string Name { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public bool Enabled { get; set; } = true;
}

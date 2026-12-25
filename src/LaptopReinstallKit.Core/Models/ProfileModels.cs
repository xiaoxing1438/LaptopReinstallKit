using System.Text.Json.Serialization;

namespace LaptopReinstallKit.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoftwareSourceMode
{
    Hybrid,
    Winget,
    Local
}

public sealed class SetupProfile
{
    public string SchemaVersion { get; set; } = "1.0";
    public string Name { get; set; } = "Unnamed Profile";
    public string Description { get; set; } = string.Empty;
    public ProfileSettings Settings { get; set; } = new();
    public List<SoftwareItemConfig> Software { get; set; } = [];
    public List<TaskItemConfig> Tasks { get; set; } = [];
}

public sealed class ProfileSettings
{
    public bool CreateRestorePointBeforeApply { get; set; } = true;
    public bool PreferLocalInstaller { get; set; }
    public string LocalInstallerDirectory { get; set; } = "./installers";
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

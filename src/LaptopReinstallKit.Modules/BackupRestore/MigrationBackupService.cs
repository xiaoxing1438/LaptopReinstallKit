using System.Collections;
using System.Text.Json;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Modules.BackupRestore;

public sealed record EnvironmentSnapshot(
    DateTimeOffset CapturedAtUtc,
    List<string> UserPathEntries,
    Dictionary<string, string> UserVariables,
    List<string> MachinePathEntries,
    Dictionary<string, string> MachineVariables);

public sealed record ConfigBackupRecord(
    string Name,
    string OriginalTemplatePath,
    bool IsDirectory,
    string RelativeBackupPath);

public sealed record BackupOperationResult(
    string Area,
    bool Succeeded,
    string Message);

public sealed class MigrationBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly IProcessRunner _processRunner;

    public MigrationBackupService(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<IReadOnlyList<BackupOperationResult>> ExportAllAsync(
        BackupConfig config,
        string baseDirectory,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var root = ResolvePath(config.BackupDirectory, baseDirectory);
        log?.Invoke($"=== 开始重装前备份导出 -> {root} (DryRun={dryRun}) ===");

        if (!dryRun)
        {
            Directory.CreateDirectory(root);
        }

        var results = new List<BackupOperationResult>();

        if (config.IncludeDrivers)
        {
            results.Add(await ExportDriversAsync(Path.Combine(root, "drivers"), dryRun, log, cancellationToken));
        }

        if (config.IncludeWifiProfiles)
        {
            results.Add(await ExportWifiProfilesAsync(Path.Combine(root, "wifi"), dryRun, log, cancellationToken));
        }

        if (config.IncludeEnvironmentVariables)
        {
            results.Add(await ExportEnvironmentVariablesAsync(Path.Combine(root, "env"), dryRun, log, cancellationToken));
        }

        if (config.IncludePersonalConfigs)
        {
            results.Add(await ExportPersonalConfigsAsync(config.PersonalConfigs, Path.Combine(root, "configs"), dryRun, log, cancellationToken));
        }

        log?.Invoke($"=== 备份导出结束：成功 {results.Count(r => r.Succeeded)}/{results.Count} 项 ===");
        return results;
    }

    public async Task<IReadOnlyList<BackupOperationResult>> RestoreAllAsync(
        BackupConfig config,
        string baseDirectory,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var root = ResolvePath(config.BackupDirectory, baseDirectory);
        log?.Invoke($"=== 开始重装后恢复 <- {root} (DryRun={dryRun}) ===");

        var results = new List<BackupOperationResult>();

        if (config.IncludeDrivers)
        {
            results.Add(await RestoreDriversAsync(Path.Combine(root, "drivers"), dryRun, log, cancellationToken));
        }

        if (config.IncludeWifiProfiles)
        {
            results.Add(await RestoreWifiProfilesAsync(Path.Combine(root, "wifi"), dryRun, log, cancellationToken));
        }

        if (config.IncludeEnvironmentVariables)
        {
            results.Add(await RestoreEnvironmentVariablesAsync(Path.Combine(root, "env"), dryRun, log, cancellationToken));
        }

        if (config.IncludePersonalConfigs)
        {
            results.Add(await RestorePersonalConfigsAsync(Path.Combine(root, "configs"), dryRun, log, cancellationToken));
        }

        log?.Invoke($"=== 恢复结束：成功 {results.Count(r => r.Succeeded)}/{results.Count} 项 ===");
        return results;
    }

    public async Task<BackupOperationResult> ExportDriversAsync(
        string driversDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var psCmd = $"Export-WindowsDriver -Online -Destination '{driversDir.Replace("'", "''")}' | Out-Null";
        if (dryRun)
        {
            log?.Invoke($"[Dry-Run] PowerShell: {psCmd}");
            return new BackupOperationResult("第三方驱动备份", true, $"演练计划：导出本机第三方驱动至 {driversDir}");
        }

        Directory.CreateDirectory(driversDir);
        var res = await _processRunner.RunAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{psCmd}\"",
            cancellationToken: ct);

        var msg = res.IsSuccess
            ? $"已导出第三方驱动到 {driversDir}"
            : $"驱动导出失败（需要管理员权限）：{res.StandardError.Trim()}";
        log?.Invoke($"[驱动备份] {msg}");
        return new BackupOperationResult("第三方驱动备份", res.IsSuccess, msg);
    }

    public async Task<BackupOperationResult> RestoreDriversAsync(
        string driversDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(driversDir))
        {
            return new BackupOperationResult("第三方驱动恢复", false, $"未找到驱动备份目录：{driversDir}");
        }

        var args = $"/add-driver \"{Path.Combine(driversDir, "*.inf")}\" /subdirs /install";
        if (dryRun)
        {
            log?.Invoke($"[Dry-Run] pnputil {args}");
            return new BackupOperationResult("第三方驱动恢复", true, $"演练计划：批量安装 {driversDir} 下的驱动");
        }

        var res = await _processRunner.RunAsync("pnputil.exe", args, cancellationToken: ct);
        var ok = res.IsSuccess || res.ExitCode == 3010 || res.ExitCode == 259;
        var msg = ok
            ? "已完成驱动批量恢复（部分驱动可能需要重启生效）"
            : $"驱动恢复失败（需要管理员权限，ExitCode={res.ExitCode}）：{res.StandardError.Trim()}";
        log?.Invoke($"[驱动恢复] {msg}");
        return new BackupOperationResult("第三方驱动恢复", ok, msg);
    }

    public async Task<BackupOperationResult> ExportWifiProfilesAsync(
        string wifiDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var args = $"wlan export profile key=clear folder=\"{wifiDir}\"";
        if (dryRun)
        {
            log?.Invoke($"[Dry-Run] netsh {args}");
            return new BackupOperationResult("Wi-Fi 配置备份", true, $"演练计划：导出 Wi-Fi 配置文件至 {wifiDir}");
        }

        Directory.CreateDirectory(wifiDir);
        var res = await _processRunner.RunAsync("netsh", args, cancellationToken: ct);
        var count = Directory.Exists(wifiDir) ? Directory.GetFiles(wifiDir, "*.xml").Length : 0;
        var msg = res.IsSuccess
            ? $"已导出 {count} 个 Wi-Fi 配置到 {wifiDir}"
            : $"Wi-Fi 导出失败（可能无无线网卡或服务未启用）：{res.StandardError.Trim()}";
        log?.Invoke($"[Wi-Fi 备份] {msg}");
        return new BackupOperationResult("Wi-Fi 配置备份", res.IsSuccess, msg);
    }

    public async Task<BackupOperationResult> RestoreWifiProfilesAsync(
        string wifiDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(wifiDir))
        {
            return new BackupOperationResult("Wi-Fi 配置恢复", false, $"未找到 Wi-Fi 备份目录：{wifiDir}");
        }

        var files = Directory.GetFiles(wifiDir, "*.xml");
        if (files.Length == 0)
        {
            return new BackupOperationResult("Wi-Fi 配置恢复", true, "备份目录中没有 Wi-Fi XML 文件，跳过");
        }

        if (dryRun)
        {
            log?.Invoke($"[Dry-Run] 将导入 {files.Length} 个 Wi-Fi XML 配置");
            return new BackupOperationResult("Wi-Fi 配置恢复", true, $"演练计划：导入 {files.Length} 个 Wi-Fi 配置");
        }

        var imported = 0;
        foreach (var file in files)
        {
            var res = await _processRunner.RunAsync("netsh", $"wlan add profile filename=\"{file}\"", cancellationToken: ct);
            if (res.IsSuccess) imported++;
        }

        var msg = $"已恢复 {imported}/{files.Length} 个 Wi-Fi 配置";
        log?.Invoke($"[Wi-Fi 恢复] {msg}");
        return new BackupOperationResult("Wi-Fi 配置恢复", imported == files.Length, msg);
    }

    public async Task<BackupOperationResult> ExportEnvironmentVariablesAsync(
        string envDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var outFile = Path.Combine(envDir, "environment.json");
        if (dryRun)
        {
            log?.Invoke($"[Dry-Run] 将导出用户与系统环境变量（含 PATH）至 {outFile}");
            return new BackupOperationResult("环境变量备份", true, $"演练计划：导出环境变量至 {outFile}");
        }

        Directory.CreateDirectory(envDir);
        var snapshot = CaptureCurrentEnvironment();
        await using var stream = File.Create(outFile);
        await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions, ct);

        var msg = $"已导出用户变量 {snapshot.UserVariables.Count} 项、用户 PATH {snapshot.UserPathEntries.Count} 条、系统 PATH {snapshot.MachinePathEntries.Count} 条";
        log?.Invoke($"[环境变量备份] {msg}");
        return new BackupOperationResult("环境变量备份", true, msg);
    }

    public async Task<BackupOperationResult> RestoreEnvironmentVariablesAsync(
        string envDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var file = Path.Combine(envDir, "environment.json");
        if (!File.Exists(file))
        {
            return new BackupOperationResult("环境变量恢复", false, $"未找到环境变量备份文件：{file}");
        }

        await using var stream = File.OpenRead(file);
        var snapshot = await JsonSerializer.DeserializeAsync<EnvironmentSnapshot>(stream, JsonOptions, ct);
        if (snapshot is null)
        {
            return new BackupOperationResult("环境变量恢复", false, "环境变量备份文件格式无效");
        }

        var currentUserPath = SplitPath(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User));
        var mergedUserPath = MergePathEntries(currentUserPath, snapshot.UserPathEntries);
        var addedPathCount = mergedUserPath.Count - currentUserPath.Count;

        if (dryRun)
        {
            log?.Invoke($"[Dry-Run] 将向用户 PATH 智能合并去重追加 {addedPathCount} 条路径，补齐缺失的用户环境变量");
            return new BackupOperationResult("环境变量恢复", true, $"演练计划：合并追加 {addedPathCount} 条用户 PATH");
        }

        if (addedPathCount > 0)
        {
            Environment.SetEnvironmentVariable("Path", string.Join(';', mergedUserPath), EnvironmentVariableTarget.User);
        }

        var restoredVars = 0;
        foreach (var (k, v) in snapshot.UserVariables)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(k, EnvironmentVariableTarget.User)))
            {
                Environment.SetEnvironmentVariable(k, v, EnvironmentVariableTarget.User);
                restoredVars++;
            }
        }

        var msg = $"已智能合并追加 {addedPathCount} 条用户 PATH，补齐 {restoredVars} 个缺失用户环境变量（保留新系统默认值不被覆盖）";
        log?.Invoke($"[环境变量恢复] {msg}");
        return new BackupOperationResult("环境变量恢复", true, msg);
    }

    public async Task<BackupOperationResult> ExportPersonalConfigsAsync(
        IReadOnlyList<PersonalConfigMapping> mappings,
        string configsDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var enabled = mappings.Where(m => m.Enabled && !string.IsNullOrWhiteSpace(m.SourcePath)).ToList();
        if (dryRun)
        {
            foreach (var m in enabled)
            {
                var expanded = Environment.ExpandEnvironmentVariables(m.SourcePath);
                var exists = m.IsDirectory ? Directory.Exists(expanded) : File.Exists(expanded);
                log?.Invoke($"[Dry-Run] 配置备份 [{m.Name}] {expanded} -> {(exists ? "存在，将备份" : "不存在，将跳过")}");
            }

            return new BackupOperationResult("个人配置备份", true, $"演练计划：检查 {enabled.Count} 项个人配置路径");
        }

        Directory.CreateDirectory(configsDir);
        var records = new List<ConfigBackupRecord>();
        var index = 0;

        foreach (var m in enabled)
        {
            var expanded = Environment.ExpandEnvironmentVariables(m.SourcePath);
            if (m.IsDirectory && Directory.Exists(expanded))
            {
                var rel = $"dir_{index++}_{Sanitize(m.Name)}";
                CopyDirectory(expanded, Path.Combine(configsDir, rel));
                records.Add(new ConfigBackupRecord(m.Name, m.SourcePath, true, rel));
                log?.Invoke($"[个人配置备份] 已备份目录：{m.Name}");
            }
            else if (!m.IsDirectory && File.Exists(expanded))
            {
                var rel = $"file_{index++}_{Path.GetFileName(expanded)}";
                File.Copy(expanded, Path.Combine(configsDir, rel), overwrite: true);
                records.Add(new ConfigBackupRecord(m.Name, m.SourcePath, false, rel));
                log?.Invoke($"[个人配置备份] 已备份文件：{m.Name}");
            }
            else
            {
                log?.Invoke($"[个人配置备份] 跳过不存在的路径：{m.Name} ({expanded})");
            }
        }

        await using var stream = File.Create(Path.Combine(configsDir, "configs-manifest.json"));
        await JsonSerializer.SerializeAsync(stream, records, JsonOptions, ct);
        return new BackupOperationResult("个人配置备份", true, $"已备份 {records.Count}/{enabled.Count} 项个人配置文件/目录");
    }

    public async Task<BackupOperationResult> RestorePersonalConfigsAsync(
        string configsDir,
        bool dryRun,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var manifestPath = Path.Combine(configsDir, "configs-manifest.json");
        if (!File.Exists(manifestPath))
        {
            return new BackupOperationResult("个人配置恢复", false, $"未找到配置备份清单：{manifestPath}");
        }

        await using var stream = File.OpenRead(manifestPath);
        var records = await JsonSerializer.DeserializeAsync<List<ConfigBackupRecord>>(stream, JsonOptions, ct) ?? [];

        if (dryRun)
        {
            foreach (var r in records)
            {
                log?.Invoke($"[Dry-Run] 将恢复 [{r.Name}] -> {Environment.ExpandEnvironmentVariables(r.OriginalTemplatePath)}");
            }

            return new BackupOperationResult("个人配置恢复", true, $"演练计划：恢复 {records.Count} 项个人配置");
        }

        var restored = 0;
        foreach (var r in records)
        {
            var src = Path.Combine(configsDir, r.RelativeBackupPath);
            var dst = Environment.ExpandEnvironmentVariables(r.OriginalTemplatePath);

            if (r.IsDirectory && Directory.Exists(src))
            {
                CopyDirectory(src, dst);
                restored++;
                log?.Invoke($"[个人配置恢复] 已恢复目录：{r.Name} -> {dst}");
            }
            else if (!r.IsDirectory && File.Exists(src))
            {
                var parent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                if (File.Exists(dst))
                {
                    File.Copy(dst, dst + ".pre-restore.bak", overwrite: true);
                }
                File.Copy(src, dst, overwrite: true);
                restored++;
                log?.Invoke($"[个人配置恢复] 已恢复文件：{r.Name} -> {dst}");
            }
        }

        return new BackupOperationResult("个人配置恢复", true, $"已恢复 {restored}/{records.Count} 项个人配置");
    }

    public static List<string> MergePathEntries(IEnumerable<string> existingEntries, IEnumerable<string> incomingEntries)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in existingEntries.Concat(incomingEntries))
        {
            var trimmed = entry.Trim().TrimEnd('\\');
            if (string.IsNullOrWhiteSpace(trimmed)) continue;
            if (seen.Add(trimmed))
            {
                result.Add(entry.Trim());
            }
        }

        return result;
    }

    public static List<string> SplitPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return [];
        return rawPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    private static EnvironmentSnapshot CaptureCurrentEnvironment()
    {
        var userVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables(EnvironmentVariableTarget.User))
        {
            var k = Convert.ToString(e.Key);
            if (!string.IsNullOrWhiteSpace(k) && !k.Equals("Path", StringComparison.OrdinalIgnoreCase))
            {
                userVars[k] = Convert.ToString(e.Value) ?? string.Empty;
            }
        }

        var machineVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables(EnvironmentVariableTarget.Machine))
        {
            var k = Convert.ToString(e.Key);
            if (!string.IsNullOrWhiteSpace(k) && !k.Equals("Path", StringComparison.OrdinalIgnoreCase))
            {
                machineVars[k] = Convert.ToString(e.Value) ?? string.Empty;
            }
        }

        return new EnvironmentSnapshot(
            DateTimeOffset.UtcNow,
            SplitPath(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User)),
            userVars,
            SplitPath(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine)),
            machineVars);
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destinationDir, Path.GetFileName(dir)));
        }
    }

    private static string ResolvePath(string configured, string baseDirectory) =>
        Path.IsPathRooted(configured) ? configured : Path.GetFullPath(Path.Combine(baseDirectory, configured));

    private static string Sanitize(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
    }
}

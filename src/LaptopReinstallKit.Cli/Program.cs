using System.Text;
using LaptopReinstallKit.Core.Abstractions;
using LaptopReinstallKit.Core.Models;
using LaptopReinstallKit.Core.Services;
using LaptopReinstallKit.Modules;

Console.OutputEncoding = Encoding.UTF8;

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    PrintHelp();
    return 0;
}

var command = args[0].ToLowerInvariant();
var profilePath = GetOption(args, "--profile") ?? ResolveDefaultProfilePath();
var baseDir = ResolveBaseDirectory(profilePath);
var services = ModuleRegistry.CreateRuntimeServices(baseDir);
var orchestrator = services.Orchestrator;

try
{
    switch (command)
    {
        case "list":
            ListTasks(orchestrator);
            return 0;

        case "scan":
            var includeSw = args.Any(a => a.Equals("--include-software", StringComparison.OrdinalIgnoreCase));
            return await RunScanAsync(orchestrator, profilePath, baseDir, includeSw);

        case "plan":
            return await RunApplyAsync(orchestrator, profilePath, baseDir, dryRun: true, noRestorePoint: false, onlyArg: GetOption(args, "--only"));

        case "apply":
            var dryRun = args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase));
            var noRp = args.Any(a => a.Equals("--no-restore-point", StringComparison.OrdinalIgnoreCase));
            return await RunApplyAsync(orchestrator, profilePath, baseDir, dryRun, noRp, GetOption(args, "--only"));

        case "history":
            return await RunHistoryAsync(services.BackupStore);

        case "revert":
            var runId = GetOption(args, "--run-id");
            if (string.IsNullOrWhiteSpace(runId))
            {
                Console.Error.WriteLine("错误：请通过 --run-id <RunId> 指定要回滚的批次（可先运行 lrk history 查看）。");
                return 1;
            }
            var onlyTask = GetOption(args, "--task");
            var revertDryRun = args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase));
            return await RunRevertAsync(orchestrator, runId, onlyTask, baseDir, revertDryRun);

        case "winget-check":
            var update = args.Any(a => a.Equals("--update", StringComparison.OrdinalIgnoreCase));
            return await RunWingetCheckAsync(services, update);

        case "battery-report":
            var outDir = GetOption(args, "--out") ?? Path.Combine(baseDir, "logs");
            var br = await services.BatteryReport.GenerateAsync(outDir);
            Console.WriteLine(br.Message);
            return br.Succeeded ? 0 : 1;

        case "backup-export":
        case "backup-restore":
            var isExport = command == "backup-export";
            var bDry = args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase));
            var customDir = GetOption(args, "--dir");
            return await RunMigrationAsync(services, profilePath, baseDir, customDir, isExport, bDry);

        default:
            Console.Error.WriteLine($"未知命令：{command}");
            PrintHelp();
            return 1;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[错误] {ex.Message}");
    return 1;
}

static void ListTasks(TaskOrchestrator orchestrator)
{
    Console.WriteLine($"已注册功能模块清单（共 {orchestrator.RegisteredTasks.Count} 项）：");
    Console.WriteLine(new string('-', 88));
    foreach (var group in orchestrator.RegisteredTasks.GroupBy(t => t.Metadata.Category).OrderBy(g => g.Key))
    {
        Console.WriteLine($"\n== {group.Key} ({group.Count()}) ==");
        foreach (var task in group.OrderBy(t => t.Metadata.Id))
        {
            var m = task.Metadata;
            Console.WriteLine($"  {m.Id}");
            Console.WriteLine($"    名称: {m.Name} | 风险: {m.RiskLevel} | 需管理员: {(m.RequiresAdmin ? "是" : "否")} | 可回滚: {(m.SupportsRevert ? "是" : "否")}");
            Console.WriteLine($"    说明: {m.Description}");
        }
    }
}

static async Task<int> RunScanAsync(TaskOrchestrator orchestrator, string? profilePath, string baseDir, bool includeSoftware)
{
    SetupProfile? profile = null;
    if (!string.IsNullOrWhiteSpace(profilePath) && File.Exists(profilePath))
    {
        profile = await ProfileLoader.LoadFromFileAsync(profilePath);
        Console.WriteLine($"已加载方案：{profile.Name} ({profilePath})");
    }

    var ctx = new TaskExecutionContext(
        RunId: $"scan-{DateTimeOffset.Now:yyyyMMdd-HHmmss}",
        DryRun: true,
        BaseDirectory: baseDir,
        Settings: profile?.Settings ?? new ProfileSettings(),
        Log: Console.WriteLine);

    var report = await orchestrator.ScanAllAsync(profile, ctx);
    Console.WriteLine();
    Console.WriteLine($"当前系统状态扫描结果（共 {report.Count} 项）：");
    Console.WriteLine(new string('-', 88));
    foreach (var item in report.OrderBy(r => r.Metadata.Category).ThenBy(r => r.Metadata.Id))
    {
        var enabledTag = item.EnabledInProfile ? "[已启用]" : "[未启用]";
        Console.WriteLine($"{enabledTag} [{item.Metadata.Category}] {item.Metadata.Name} ({item.Metadata.Id})");
        Console.WriteLine($"  状态: {item.CheckResult.Status} - {item.CheckResult.Summary}");
        if (!string.IsNullOrWhiteSpace(item.CheckResult.CurrentValue))
        {
            Console.WriteLine($"  当前: {item.CheckResult.CurrentValue} | 目标: {item.CheckResult.DesiredValue}");
        }
    }

    if (includeSoftware && profile is not null)
    {
        Console.WriteLine();
        Console.WriteLine("软件安装状态扫描：");
        Console.WriteLine(new string('-', 88));
        var swReport = await orchestrator.ScanSoftwareAsync(profile, ctx);
        foreach (var sw in swReport)
        {
            var tag = sw.IsInstalled ? "[已安装]" : "[未安装]";
            var localTag = sw.HasLocalInstaller ? "(含本地安装包)" : string.Empty;
            Console.WriteLine($"{tag} {sw.Config.Name} ({sw.Config.WingetId ?? sw.Config.Id}) {localTag}");
        }
    }

    return 0;
}

static async Task<int> RunApplyAsync(
    TaskOrchestrator orchestrator,
    string? profilePath,
    string baseDir,
    bool dryRun,
    bool noRestorePoint,
    string? onlyArg)
{
    if (string.IsNullOrWhiteSpace(profilePath) || !File.Exists(profilePath))
    {
        Console.Error.WriteLine($"错误：找不到方案文件：{profilePath}");
        return 1;
    }

    var profile = await ProfileLoader.LoadFromFileAsync(profilePath);
    if (noRestorePoint)
    {
        profile.Settings.CreateRestorePointBeforeApply = false;
    }

    HashSet<string>? onlyIds = null;
    if (!string.IsNullOrWhiteSpace(onlyArg))
    {
        onlyIds = onlyArg
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    var runId = $"run-{DateTimeOffset.Now:yyyyMMdd-HHmmss}";
    var ctx = new TaskExecutionContext(
        RunId: runId,
        DryRun: dryRun,
        BaseDirectory: baseDir,
        Settings: profile.Settings,
        Log: Console.WriteLine);

    var report = await orchestrator.ExecuteProfileAsync(profile, ctx, onlyIds);

    Console.WriteLine();
    Console.WriteLine("执行汇总：");
    Console.WriteLine(new string('-', 88));
    foreach (var r in report.Results)
    {
        Console.WriteLine($"[{r.Outcome}] {r.TaskName} ({r.TaskId}) -> {r.Message}");
    }

    if (report.FailedResults.Count > 0)
    {
        var retryIds = string.Join(',', report.FailedResults.Select(f => f.TaskId));
        Console.WriteLine();
        Console.WriteLine($"提示：有 {report.FailedResults.Count} 项失败，可使用以下命令仅重试失败项：");
        Console.WriteLine($"  lrk apply --profile \"{profilePath}\" --only \"{retryIds}\"");
    }

    return report.FailedResults.Count > 0 ? 2 : 0;
}

static async Task<int> RunHistoryAsync(IBackupStore backupStore)
{
    var runs = await backupStore.ListRunsAsync();
    if (runs.Count == 0)
    {
        Console.WriteLine("当前还没有可回滚的执行快照记录。");
        return 0;
    }

    Console.WriteLine("可回滚快照列表：");
    Console.WriteLine(new string('-', 88));
    foreach (var r in runs)
    {
        Console.WriteLine($"RunId: {r.RunId} | 时间: {r.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} | 方案: {r.ProfileName} | 快照数: {r.SnapshotCount}");
    }

    return 0;
}

static async Task<int> RunRevertAsync(
    TaskOrchestrator orchestrator,
    string runId,
    string? onlyTaskId,
    string baseDir,
    bool dryRun)
{
    var ctx = new TaskExecutionContext(
        RunId: $"revert-{DateTimeOffset.Now:yyyyMMdd-HHmmss}",
        DryRun: dryRun,
        BaseDirectory: baseDir,
        Settings: new ProfileSettings(),
        Log: Console.WriteLine);

    var results = await orchestrator.RevertRunAsync(runId, ctx, onlyTaskId);
    foreach (var r in results)
    {
        Console.WriteLine($"[{r.Outcome}] {r.TaskName} ({r.TaskId}) -> {r.Message}");
    }

    return results.Any(r => r.Outcome == ExecutionOutcome.Failed) ? 2 : 0;
}

static async Task<int> RunWingetCheckAsync(RuntimeServices services, bool update)
{
    var status = await services.WingetEnvironment.CheckAsync();
    Console.WriteLine(status.Summary);
    if (!status.IsAvailable) return 1;

    if (update)
    {
        var (ok, msg) = await services.WingetEnvironment.InitializeSourcesAsync(dryRun: false);
        Console.WriteLine(msg);
        return ok ? 0 : 1;
    }

    return 0;
}

static async Task<int> RunMigrationAsync(
    RuntimeServices services,
    string? profilePath,
    string baseDir,
    string? customDir,
    bool isExport,
    bool dryRun)
{
    var backupCfg = new BackupConfig();
    if (!string.IsNullOrWhiteSpace(profilePath) && File.Exists(profilePath))
    {
        var profile = await ProfileLoader.LoadFromFileAsync(profilePath);
        backupCfg = profile.Backup;
    }

    if (!string.IsNullOrWhiteSpace(customDir))
    {
        backupCfg.BackupDirectory = customDir;
    }

    var results = isExport
        ? await services.MigrationBackup.ExportAllAsync(backupCfg, baseDir, dryRun, Console.WriteLine)
        : await services.MigrationBackup.RestoreAllAsync(backupCfg, baseDir, dryRun, Console.WriteLine);

    Console.WriteLine();
    foreach (var r in results)
    {
        Console.WriteLine($"[{(r.Succeeded ? "OK" : "FAIL")}] {r.Area} -> {r.Message}");
    }

    return results.All(r => r.Succeeded) ? 0 : 2;
}

static string? GetOption(string[] args, string optionName)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i].Equals(optionName, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return null;
}

static string ResolveDefaultProfilePath()
{
    var candidates = new[]
    {
        Path.Combine(Environment.CurrentDirectory, "profiles", "default.laptop.json"),
        Path.Combine(AppContext.BaseDirectory, "profiles", "default.laptop.json")
    };

    return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
}

static string ResolveBaseDirectory(string? profilePath)
{
    if (!string.IsNullOrWhiteSpace(profilePath) && File.Exists(profilePath))
    {
        var profileDir = Path.GetDirectoryName(Path.GetFullPath(profilePath));
        if (!string.IsNullOrEmpty(profileDir))
        {
            var parent = Directory.GetParent(profileDir);
            if (parent is not null && string.Equals(Path.GetFileName(profileDir), "profiles", StringComparison.OrdinalIgnoreCase))
            {
                return parent.FullName;
            }

            return profileDir;
        }
    }

    return Environment.CurrentDirectory;
}

static void PrintHelp()
{
    Console.WriteLine("""
LaptopReinstallKit CLI (lrk) - 笔记本重装系统装机、优化与迁移工具

用法:
  lrk list                                                       列出全部已注册功能项
  lrk scan           [--profile <path>] [--include-software]     只读扫描本机优化与软件状态
  lrk plan           [--profile <path>]                          演练预览（Dry-Run），不改动系统
  lrk apply          [--profile <path>] [--dry-run] [--no-restore-point] [--only id1,id2]
                                                                 无人值守执行装机与优化
  lrk history                                                    查看历次可回滚快照列表
  lrk revert         --run-id <RunId> [--task <TaskId>] [--dry-run]
                                                                 按批次或单项回滚修改
  lrk winget-check   [--update]                                  检测 Winget 状态并可选更新源
  lrk battery-report [--out <dir>]                               生成笔记本电池健康 HTML 报告
  lrk backup-export  [--profile <path>] [--dir <path>] [--dry-run]  重装前导出驱动/Wi-Fi/配置/环境变量
  lrk backup-restore [--profile <path>] [--dir <path>] [--dry-run]  重装后恢复驱动/Wi-Fi/配置/环境变量
""");
}

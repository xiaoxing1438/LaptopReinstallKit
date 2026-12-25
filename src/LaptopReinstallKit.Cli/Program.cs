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
var orchestrator = ModuleRegistry.CreateDefaultOrchestrator(baseDir);

try
{
    switch (command)
    {
        case "list":
            ListTasks(orchestrator);
            return 0;

        case "scan":
            return await RunScanAsync(orchestrator, profilePath, baseDir);

        case "plan":
            return await RunApplyAsync(orchestrator, profilePath, baseDir, dryRun: true);

        case "apply":
            var dryRun = args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase));
            return await RunApplyAsync(orchestrator, profilePath, baseDir, dryRun);

        case "revert":
            var runId = GetOption(args, "--run-id");
            if (string.IsNullOrWhiteSpace(runId))
            {
                Console.Error.WriteLine("错误：请通过 --run-id <RunId> 指定要回滚的批次。");
                return 1;
            }
            var revertDryRun = args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase));
            return await RunRevertAsync(orchestrator, runId, baseDir, revertDryRun);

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
    Console.WriteLine("已注册功能模块清单：");
    Console.WriteLine(new string('-', 80));
    foreach (var task in orchestrator.RegisteredTasks.OrderBy(t => t.Metadata.Category).ThenBy(t => t.Metadata.Id))
    {
        var m = task.Metadata;
        Console.WriteLine($"[{m.Category}] {m.Id}");
        Console.WriteLine($"  名称: {m.Name} | 风险: {m.RiskLevel} | 需管理员: {(m.RequiresAdmin ? "是" : "否")} | 可回滚: {(m.SupportsRevert ? "是" : "否")}");
        Console.WriteLine($"  说明: {m.Description}");
    }
}

static async Task<int> RunScanAsync(TaskOrchestrator orchestrator, string? profilePath, string baseDir)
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
    Console.WriteLine("当前系统状态扫描结果：");
    Console.WriteLine(new string('-', 80));
    foreach (var item in report)
    {
        var enabledTag = item.EnabledInProfile ? "[方案已启用]" : "[方案未启用]";
        Console.WriteLine($"{enabledTag} {item.Metadata.Name} ({item.Metadata.Id})");
        Console.WriteLine($"  状态: {item.CheckResult.Status} - {item.CheckResult.Summary}");
        if (!string.IsNullOrWhiteSpace(item.CheckResult.CurrentValue))
        {
            Console.WriteLine($"  当前: {item.CheckResult.CurrentValue} | 目标: {item.CheckResult.DesiredValue}");
        }
    }

    return 0;
}

static async Task<int> RunApplyAsync(TaskOrchestrator orchestrator, string? profilePath, string baseDir, bool dryRun)
{
    if (string.IsNullOrWhiteSpace(profilePath) || !File.Exists(profilePath))
    {
        Console.Error.WriteLine($"错误：找不到方案文件：{profilePath}");
        return 1;
    }

    var profile = await ProfileLoader.LoadFromFileAsync(profilePath);
    var runId = $"run-{DateTimeOffset.Now:yyyyMMdd-HHmmss}";
    var ctx = new TaskExecutionContext(
        RunId: runId,
        DryRun: dryRun,
        BaseDirectory: baseDir,
        Settings: profile.Settings,
        Log: Console.WriteLine);

    var report = await orchestrator.ExecuteProfileAsync(profile, ctx);

    Console.WriteLine();
    Console.WriteLine("执行汇总：");
    Console.WriteLine(new string('-', 80));
    foreach (var r in report.Results)
    {
        Console.WriteLine($"[{r.Outcome}] {r.TaskName} ({r.TaskId}) -> {r.Message}");
    }

    var hasFailure = report.Results.Any(r => r.Outcome == ExecutionOutcome.Failed);
    return hasFailure ? 2 : 0;
}

static async Task<int> RunRevertAsync(TaskOrchestrator orchestrator, string runId, string baseDir, bool dryRun)
{
    var ctx = new TaskExecutionContext(
        RunId: $"revert-{DateTimeOffset.Now:yyyyMMdd-HHmmss}",
        DryRun: dryRun,
        BaseDirectory: baseDir,
        Settings: new ProfileSettings(),
        Log: Console.WriteLine);

    var results = await orchestrator.RevertRunAsync(runId, ctx);
    foreach (var r in results)
    {
        Console.WriteLine($"[{r.Outcome}] {r.TaskName} -> {r.Message}");
    }

    return results.Any(r => r.Outcome == ExecutionOutcome.Failed) ? 2 : 0;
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
LaptopReinstallKit CLI (lrk) - 笔记本重装系统装机与优化工具

用法:
  lrk list                                     列出所有已注册的功能项
  lrk scan   [--profile <path>]                只读扫描当前系统状态
  lrk plan   [--profile <path>]                演练预览（Dry-Run），不改动系统
  lrk apply  [--profile <path>] [--dry-run]    按方案执行装机与系统优化
  lrk revert --run-id <RunId> [--dry-run]      根据备份快照回滚指定批次
""");
}

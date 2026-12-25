# LaptopReinstallKit 架构设计文档

## 1. 架构总览

系统采用 **四层解耦 + 插件化任务项 + 配置驱动（Config-Driven）** 架构，保证 GUI 与 CLI 共享 100% 相同的执行引擎和安全机制。

```text
+---------------------------------------------------------------+
|               Presentation Layer (表现层 / 交互层)              |
|   LaptopReinstallKit.App (WPF)  |  LaptopReinstallKit.Cli     |
+---------------------------------+-----------------------------+
                                  |
                                  v
+---------------------------------------------------------------+
|                Core Engine Layer (核心引擎层)                  |
|  - TaskOrchestrator (依赖调度 / Dry-Run / 进度事件 / 取消令牌)  |
|  - ProfileLoader (JSON 方案读写 / 校验 / 多方案合并)            |
|  - SafetyGuard (系统还原点 / 注册表导出快照 / 审计日志)         |
|  - Contracts (ISetupTask / ISoftwareProvider / IBackupService)|
+---------------------------------------------------------------+
                                  |
                                  v
+---------------------------------------------------------------+
|                 Modules Layer (功能模块层)                     |
|  - SoftwareModule (Winget + 本地离线静默安装混合引擎)          |
|  - SystemTweakModule (资源管理器 / 右键菜单 / 任务栏 / 性能)   |
|  - PrivacyDebloatModule (遥测 / 广告推荐 / 内置 Appx 精简)     |
|  - LaptopPowerModule (电源计划 / 插电与电池策略 / 合盖与休眠)  |
|  - BackupRestoreModule (驱动导出恢复 / Wi-Fi / 个人配置迁移)   |
+---------------------------------------------------------------+
                                  |
                                  v
+---------------------------------------------------------------+
|              Windows Native Layer (系统能力层)                 |
|  Registry / Win32 / WMI / powercfg / winget / pnputil / DISM  |
+---------------------------------------------------------------+
```

## 2. 统一任务生命周期 (`ISetupTask`)

为了实现“**每一项功能都能清晰核对、安全演练、可靠回滚**”，所有功能项都必须实现统一契约：

1. **元数据声明 (`TaskMetadata`)**
   - `Id`：全局唯一标识（如 `tweak.explorer.show-file-extensions`）
   - `Name` / `Description`：中文名称与详细说明
   - `Category`：所属分类（软件 / 系统外观 / 隐私精简 / 笔记本电源 / 备份恢复）
   - `RiskLevel`：`Safe` / `Moderate` / `Advanced`
   - `RequiresAdmin`：是否需要管理员权限
   - `RequiresReboot`：生效是否需要重启或重启资源管理器
   - `SupportsRevert`：是否支持一键回滚
2. **标准执行流水线**
   - `CheckAsync()`：检测当前系统状态（已应用 / 未应用 / 部分匹配 / 不适用）
   - `BackupAsync()`：在修改前保存原始值快照（注册表值、服务启动类型、原电源 GUID 等）
   - `ApplyAsync()`：执行变更（支持 `DryRun` 标志，仅输出将执行的命令与目标，不实际改动系统）
   - `VerifyAsync()`：执行后再次检测，确认目标状态真正生效
   - `RevertAsync()`：基于快照恢复到修改前的原始状态

## 3. 混合软件安装引擎设计

`SoftwareModule` 抽象统一的 `ISoftwareProvider`，按以下优先级调度：

1. **本地离线优先或兜底（可配置）**：
   - 检查 `installers/`（或用户指定的 U 盘目录）下是否存在对应安装包。
   - 支持 `.exe` / `.msi` 自定义静默参数（如 `/S`、`/VERYSILENT`、`/qn`），可选校验 SHA-256 哈希。
2. **Winget 在线安装**：
   - 自动检测 `winget` 可用性与源状态，统一注入 `--silent --accept-package-agreements --accept-source-agreements --exact`。
   - 先执行检测（`winget list --id <Id> -e`），已安装则跳过，确保幂等性。
3. **装机失败容错**：
   - 单款软件失败不中断整体流程，记录详细退出码和输出日志，结束时统一汇总并支持“仅重试失败项”。

## 4. 安全与审计机制

- **权限分级**：只读检测（Check）与计划预览（Plan / Dry-Run）无需管理员权限即可运行；实际写入时自动检测提权。
- **执行前快照**：每次批量执行生成唯一 `RunId`，在 `backups/<RunId>/` 下保存回滚清单（JSON）与注册表原始值，支持按批次一键撤销。
- **结构化日志**：所有操作同步写入实时 UI 控制台和 `logs/<date>_<RunId>.log`。
- **系统还原点**：在执行包含 `Moderate` 或 `Advanced` 项的批次前，提供自动创建 Windows 系统还原点开关。

## 5. 发布与便携策略

- **日常开发**：依赖本机 `.NET 10 SDK`，`dotnet build` / `dotnet test` 秒级编译验证。
- **装机便携包**：使用 `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`，输出可直接拷贝至 U 盘或 D 盘，在全新安装的 Windows 10/11 笔记本上零依赖运行。

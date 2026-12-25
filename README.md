# LaptopReinstallKit

一款面向 **Windows 10/11 笔记本重装系统后** 的自动化装机、系统优化与配置恢复工具。

## 核心设计目标

- **绿色便携**：基于 `.NET + WPF (Fluent UI)` 开发，支持发布为单文件或免安装绿色包，放 U 盘 / D 盘双击即用。
- **双模式交互**：支持 **桌面图形界面（GUI）** 勾选与预览，同时支持 **命令行（CLI）** 无人值守一键执行。
- **混合装机源**：优先使用 **Winget** 在线静默安装，同时支持读取本地目录的 **离线安装包**（`.exe` / `.msi`）静默安装。
- **可核对、可预览、可回滚**：所有功能遵循 `检测 (Check) → 备份 (Backup) → 执行 (Apply) → 校验 (Verify) → 回滚 (Revert)` 统一生命周期，支持 `Dry-Run` 演练模式，便于逐项核对与安全执行。
- **配置驱动**：软件清单与优化开关保存在 JSON 方案文件中（`profiles/`），可随 Git 版本化管理，支持为不同笔记本维护多套配置。

## 目录结构

```text
LaptopReinstallKit/
├── docs/
│   ├── ARCHITECTURE.md         # 系统架构与安全设计文档
│   └── FEATURE_CHECKLIST.md    # 逐项功能核对清单（用于与作者逐条确认）
├── profiles/
│   └── default.laptop.json     # 示例配置方案模板
├── installers/                 # 本地离线安装包目录（.gitignore 忽略二进制）
├── src/
│   ├── LaptopReinstallKit.Core/      # 核心引擎、抽象接口、配置加载、备份与回滚
│   ├── LaptopReinstallKit.Modules/   # 各业务功能模块（软件、系统优化、电源、精简、备份）
│   ├── LaptopReinstallKit.Cli/       # 命令行无人值守入口
│   └── LaptopReinstallKit.App/       # WPF Fluent UI 桌面端
├── tests/
│   └── LaptopReinstallKit.Tests/     # 单元测试与引擎校验
└── LaptopReinstallKit.slnx           # 解决方案文件
```

## 开发与构建

```powershell
# 还原并编译
dotnet build

# 运行单元测试
dotnet test

# 启动 CLI 查看帮助或演练执行
dotnet run --project src/LaptopReinstallKit.Cli -- --help
dotnet run --project src/LaptopReinstallKit.Cli -- plan --profile profiles/default.laptop.json

# 启动桌面 GUI
dotnet run --project src/LaptopReinstallKit.App
```

## Git 协作规范

- `main`：始终保持可编译、测试通过的稳定基线。
- 后续按功能模块拆分分支或原子提交，采用 Conventional Commits 风格：
  - `feat(software): ...` 新增软件安装能力
  - `feat(tweak): ...` 新增系统/笔记本优化项
  - `fix(core): ...` 修复引擎或回滚问题
  - `docs: ...` 文档与核对清单更新
- 每完成一个模块或功能项，都会对照 [`docs/FEATURE_CHECKLIST.md`](docs/FEATURE_CHECKLIST.md) 逐项核对后再推进下一项。

# AstralParty Mods 工作区

用于长期开发与维护《吉星派对 / Astral Party》（CesiumLoader + AstralParty.Toys）系列模组。

## 目录结构

```text
astral-party-toys/
├── AGENTS.md                    # 开发、风险 Review、Test 关键链路约束与打包规范
├── Directory.Build.props        # 共享编译配置（自动发现 CesiumLoader.SDK 与游戏程序集）
├── AstralPartyMods.sln          # 多模组解决方案
├── local.props.example          # 可选：自定义本机路径模板（复制为 local.props 使用）
├── .githooks/                   # 仓库共享 Git 提交/推送门禁（通过 setup-hooks.ps1 启用）
├── scripts/
│   ├── setup-hooks.ps1          # 一键启用 .githooks/ 提交与推送审查
│   ├── sync-refs.ps1            # 将本机 SDK 与游戏程序集只读同步到 refs/
│   ├── build-mod.ps1            # 编译、按规范打包 dist/<ModId>-<ver>.zip、自动包审查、可选部署
│   ├── downsample-image.ps1     # 可选：高分辨率图片一键下采样/裁剪为轻量图标
│   └── checks/                  # pre-commit / pre-push / 包与图片分辨率审查脚本
└── mods/
    ├── RoomSettingMemoryMod/      # 记到起房间配置（按模式记住上次开局设置）
    ├── ReconnectReturnTeamMod/    # 不要把我一个人留在这绝望的地方口牙（闪退重连打完自动回队/回房）
    └── PveSelectEnhanceMod/       # PVE 对局选择增强（PVE 选怪弹窗按怪物种类原地折叠等）
```

## 开发环境准备（Windows 标准目录规范）

| 组件 | 推荐安装命令 | 规范安装路径 | 必需程度 |
| --- | --- | --- | --- |
| **.NET 10 SDK (x64, LTS)** | `winget install --id Microsoft.DotNet.SDK.10 -e` | `C:\Program Files\dotnet\`（官方默认） | **必需**（编译 `netstandard2.0` 模组 DLL，并作为 `apcsm` 的 `net10.0` 运行时） |
| **.NET 8 SDK (x64, LTS)** | `winget install --id Microsoft.DotNet.SDK.8 -e` | `C:\Program Files\dotnet\`（官方默认） | 可选（多版本并行兼容） |
| **CesiumLoader CLI (`apcsm`)** | `dotnet tool install -g apcsm` | `%USERPROFILE%\.dotnet\tools\`（NuGet 全局工具默认） | **强烈推荐**（提供 `apcsm check` / `refs` / `package` / `logs` 及官方 Roslyn 分析器） |
| **VS Code C# Dev Kit / C# 扩展** | 在 VS Code 扩展市场安装 `ms-dotnettools.csharp` | VS Code 用户扩展目录 | 可选（代码补全与静态诊断） |

> 安装 .NET SDK 后请重开终端使 `PATH` 生效，验证 `dotnet --list-sdks` 正常显示已安装版本。若新机未配置默认 NuGet 源，先执行 `dotnet nuget add source https://api.nuget.org/v3/index.json -n nuget.org`。

## 常用开发流程

```powershell
# 0. 首次克隆或换机启用 Git 提交/推送审查钩子
.\scripts\setup-hooks.ps1

# 1. 可选：将本机 SDK 与游戏引用只读同步到工作区 refs/（未同步时 Directory.Build.props 也会自动回退定位）
.\scripts\sync-refs.ps1

# 2. 编译、生成标准 ZIP（输出到 dist/）并自动执行包结构与图片分辨率审查
.\scripts\build-mod.ps1 -ModId RoomSettingMemoryMod

# 3. 退出游戏后直接部署到游戏 mods/ 目录（自动保留玩家已有 config.json）
.\scripts\build-mod.ps1 -ModId RoomSettingMemoryMod -Deploy

# 4. 如引入高分辨率图片，可按需下采样为轻量图标（默认输出新文件，不覆盖原图）
.\scripts\downsample-image.ps1 -InputPath path\to\icon.png -MaxDimension 512

# 5. 如已安装 apcsm，可执行官方静态与配置一致性预检
apcsm check mods\RoomSettingMemoryMod
```

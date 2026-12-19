# AstralParty Mods 工作区

用于长期开发与维护《吉星派对 / Astral Party》（CesiumLoader + AstralParty.Toys）系列模组。

## 目录结构

```text
astral-party-toys/
├── Directory.Build.props        # 共享编译配置（自动发现 CesiumLoader.SDK 与游戏程序集）
├── AstralPartyMods.sln          # 多模组解决方案
├── local.props.example          # 可选：自定义本机路径模板（复制为 local.props 使用）
├── scripts/
│   ├── sync-refs.ps1            # 将本机 SDK 与游戏程序集只读同步到 refs/
│   └── build-mod.ps1            # 编译、按 Toys 规范打包 dist/<ModId>-<ver>.zip、可选部署
└── mods/
    ├── RoomSettingMemoryMod/      # 记到起房间配置（按模式记住上次开局设置）
    └── ReconnectReturnTeamMod/    # 不要把我一个人留在这绝望的地方口牙（闪退重连打完自动回队/回房）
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
# 1. 可选：将本机 SDK 与游戏引用只读同步到工作区 refs/（未同步时 Directory.Build.props 也会自动回退定位）
.\scripts\sync-refs.ps1

# 2. 编译并生成可供 AstralParty.Toys「导入模组包」使用的标准 ZIP（输出到 dist/）
.\scripts\build-mod.ps1 -ModId RoomSettingMemoryMod

# 3. 退出游戏后直接部署到游戏 mods/ 目录（自动保留玩家已有 config.json）
.\scripts\build-mod.ps1 -ModId RoomSettingMemoryMod -Deploy

# 4. 如已安装 apcsm，可执行官方静态与配置一致性预检
apcsm check mods\RoomSettingMemoryMod
```

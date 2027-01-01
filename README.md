# AstralParty Mods 工作区

用于长期开发与维护《吉星派对 / Astral Party》（CesiumLoader + AstralParty.Toys）系列模组。

## 目录结构

```text
astral-party-toys/
├── AGENTS.md                    # 开发、非侵入设计原则、Test 关键链路约束与打包规范
├── docs/
│   ├── CR-CHECKLIST.md          # 按需读取：动工前 4 行设计契约、6 维对抗式 CR 清单与引擎坑索引
│   ├── RELEASE-WORKFLOW.md      # 按需读取：发版体检、玩家文案分级审改、发版档案与 Forge 网页投稿流程
│   └── releases/<ModId>/        # 发版投放档案（release.json、纯文本 description.txt、封面与外链素材清单，不打进分发包）
├── Directory.Build.props        # 共享编译配置（自动发现 CesiumLoader.SDK 与游戏程序集）
├── AstralPartyMods.sln          # 多模组解决方案
├── local.props.example          # 可选：自定义本机路径模板（复制为 local.props 使用）
├── .githooks/                   # 仓库共享 Git 提交/推送门禁（通过 setup-hooks.ps1 启用）
├── scripts/
│   ├── setup-hooks.ps1          # 一键启用 .githooks/ 提交与推送审查
│   ├── sync-refs.ps1            # 将本机 SDK 与游戏程序集只读同步到 refs/
│   ├── inspect-runtime.ps1      # 开发者辅助：用 Mono.Cecil 速查游戏 Runtime IL 与调用点
│   ├── new-mod.ps1              # 一键生成新模组标准骨架并注册到 .sln
│   ├── build-mod.ps1            # 编译、按规范打包 dist/<ModId>-<ver>.zip、自动包审查、可选部署
│   ├── test-logic.ps1           # 零框架关键纯逻辑回归（边界条件与序列化容错）
│   ├── preflight.ps1            # 发版/投稿前一键体检（版本、兼容速览、构建、审查、回归、封面与日志）
│   ├── downsample-image.ps1     # 可选：高分辨率图片一键下采样/裁剪为轻量图标
│   └── checks/                  # pre-commit / pre-push / 包与图片分辨率审查脚本
└── mods/
    ├── RoomSettingMemoryMod/      # 记到起房间配置（按模式记住上次开局设置）
    ├── ReconnectReturnTeamMod/    # 不要把我一个人留在这绝望的地方口牙（闪退重连打完自动回队/回房）
    ├── PveSelectEnhanceMod/       # PVE 对局选择增强（棋盘直点选怪、选框行动序与怪物类别筛选、同格按挑战序排列）
    ├── FemmeSouleMoveMod/         # 这是何物（梵熏儿沿视口边缘圆角无缝巡游，鼠标穿透）
    ├── ManosabaRefuteCutInMod/    # 異議あり！（艾玛/希罗/雪莉/汉娜战斗击杀、闪避成功与闪避反击时播放魔女审判同款论破演出）
    └── DyingMessageMod/           # 死亡讯息（手牌/主动技能/棋盘队友/动态陷阱地块等触发源将致死时纯泛红预警，综合结算增减伤、护盾与锁血）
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

# 0.5 推荐从 main 切独立分支开发（主工作区有未提交改动或并行开发时统一放到 .worktree/<slug>/）
git worktree add -b feat/my-mod .worktree/my-mod main

# 1. 新建一个符合规范的模组骨架（自动加入 .sln 并同步 sidecar/config.json）
.\scripts\new-mod.ps1 -ModId MyNewMod -Name "我的新模组" -Description "一句话说明用途"

# 2. 可选：将本机 SDK 与游戏引用只读同步到工作区 refs/（未同步时 Directory.Build.props 也会自动回退定位）
.\scripts\sync-refs.ps1

# 3. 编译、生成标准 ZIP（输出到 dist/）并自动执行包结构与默认配置摘要审查
.\scripts\build-mod.ps1 -ModId PveSelectEnhanceMod

# 4. 退出游戏后直接部署到游戏 mods/ 目录（自动保留玩家已有 config.json 并同步 data/、sounds/）
.\scripts\build-mod.ps1 -ModId PveSelectEnhanceMod -Deploy

# 5. 发版 / 投稿 Forge 前一键体检（版本一致性 + 构建 + apcsm check/verify + 纯逻辑回归 + 可选封面与日志抽查）
.\scripts\preflight.ps1 -ModId PveSelectEnhanceMod -CoverPath path\to\cover.png -CheckLogs

# 6. 如引入高分辨率图片，可按需下采样为轻量图标（默认输出新文件，不覆盖原图）
.\scripts\downsample-image.ps1 -InputPath path\to\icon.png -MaxDimension 512
```

# AstralParty Mods 开发、审查与 AI 协作规范

本仓库管理《吉星派对 / Astral Party》（CesiumLoader + AstralParty.Toys）多模组项目，目标运行环境为 Unity IL2CPP + HybridCLR 热更（`netstandard2.0`）。

官方完整审核清单参考：[CesiumLoader MOD-REVIEW-CHECKLIST](https://github.com/higashitaniyume/CesiumLoader/blob/master/docs/MOD-REVIEW-CHECKLIST.md)。

---

## 1. HybridCLR 与引擎硬性红线（编译期 + `apcsm check` 自动拦截）

- 禁止使用被 HybridCLR AOT 裁剪的 BCL / IO API（`CESIUM001` / `CESIUM002`）：禁止 `FileStream`、`StreamReader`、`StreamWriter`、`FileInfo`、`DirectoryInfo`、`Assembly.Location`、`AppDomain.CurrentDomain.BaseDirectory`、`DateTimeOffset.ToUnixTime*`、任意 `[DllImport]` / P/Invoke。
  - 安全替代：`SdkFile` / 单参 `File.ReadAllText` / `WriteAllText`、`SdkPath`、`DateTime.UtcNow`。
- 禁止直接覆写游戏 S2C RPC 回调槽位（`CESIUM003` / `CESIUM006`）：统一订阅 `GameEvents` 或 `RpcCallbackHub`。
- 禁止在含 `try/catch` 的同一方法里直调 Unity ECall（`CESIUM004`）：改用 SDK 封装或拆至 `[MethodImpl(MethodImplOptions.NoInlining)]` 独立方法。
- 键位类配置项名称必须以 `Key` 结尾（`CESIUM005`），且所有 `[ModConfigDefaults]` 必须提供简体中文说明（`zh-Hans`）。

---

## 2. 编码设计规范与风险红线（非侵入优先）

1. **白名单作用域隔离（宁漏不串）**：凡修改游戏共享状态、挂载 UI/组件、拦截输入或发 RPC，必须按「场景 × 面板 × 模式 × 身份」定义白名单生效域（禁靠黑名单拉黑已知特殊模式）；离开作用域即刻收尾，异步 S2C / 延迟回调落地前须二次校验仍在目标作用域。
2. **非侵入优先 & 所有权可逆**：UI 增强优先旁路叠加独立组件，不原地篡改游戏池化项（`GList`/对象池）共享字体或材质，不用 `onClick.Set` 独占抹除原版/其他 Mod 监听；必须修改游戏共享字段时，按字段追踪所有权，在离场、`enabled` 或单个子开关关闭、`OnUnload()` 时精确回滚且不误伤玩家同会话手改。
3. **宿主真源对齐（先核 IL 再写判断）**：凡依赖游戏内部状态机、配表字段语义、返回栈或场景时序的逻辑，设计前先用 `.\scripts\inspect-runtime.ps1` 核验 `AstralParty.Runtime.dll` 真实实现，运行时以游戏原生判定 API 为第一真源，兼顾防误注入与防过严误杀。
4. **开关对称与反风暴**：`enabled: false` 启动零事件挂载，热重载切换即时生效；上行 C2S RPC 须能静态证明无递归回流与无限重试，并带身份/状态门控；仅在 `dirty` 时写盘；非必要不覆写 `OnUpdate()`，确需每帧必须有活跃态门控；面板重开防重复绑定监听。
5. **配置与持久化演进兼容**：`config.json` 与运行态文件（`state.json`/`session.json`）严格分离；`OnInitialize`/`OnConfigChanged` 统一执行 `PopulateDefaults → SaveIfDirty → LoadFrom`；持久化带 `schemaVersion`，对缺失字段、损坏 JSON、过期/未解锁项与旧脏键安全降级清洗；业务记录以权威 S2C 为准而非客户端乐观假设。
6. **权限最小化、敏感操作与隐私**：`Network` 仅用于外网并须披露目标域名与开关；游戏上行 RPC 声明 `GameActions`，自目录写文件声明 `FileWrite`；货币消耗、购买、抽卡、踢人、解散房间等敏感 RPC 严禁静默自动触发；观战/回放与单人/联机严格隔离（自动化代打仅限本地自用）；严禁提交本机绝对路径、`local.props`、运行态文件、账号凭据、`watchCode` 或平台 Token（`fhy_*`/`ghp_*`）。

---

## 3. 事前轻契约与分级 CR 建设

- **动工前 4 行设计契约**：凡涉及写游戏共享状态、改 UI、拦截输入或发 C2S RPC，写代码前先明确 ① 写入面（改哪些宿主对象/文件/RPC）② 白名单生效域与离场收尾 ③ 关开关/卸载回滚方式 ④ 关键判断已核 IL 的游戏方法。
- **两级 CR 触发门槛**（详见按需清单 [docs/CR-CHECKLIST.md](docs/CR-CHECKLIST.md)）：
  - **免独立 CR（自检 + `preflight`）**：纯文案/README、图标/样式微调、无副作用的只读展示小改。
  - **强制独立视角 CR（新会话 / fork / 独立子代理，逐项对照 `docs/CR-CHECKLIST.md` 并核验 IL）**：新 Mod 首发、修改游戏共享状态/池化 UI、新增或改动 C2S RPC、修改持久化结构、修复影响玩家体验的线上 Bug。

---

## 4. Test 约束（严守关键链路原则，防止测试膨胀）

本仓库为游戏热更模组项目，游戏运行时交互高度依赖 Unity / IL2CPP 环境，堆砌大量 mock 单元测试收益极低且维护成本高：

- **默认不要求新增自动化测试**：纯事件胶水、UI 字段读取、配置声明等代码**禁止**为了凑覆盖率编写 mock 单测，也**禁止**为了可测性对生产代码做无意义的接口拆分或过度重构。
- **仅允许针对以下 3 类高价值纯逻辑关键链路编写轻量测试**（零 Unity 依赖，按模组独立存放于 `scripts/tests/<ModId>.ps1`，由 `scripts/test-logic.ps1` 自动发现执行）：
  1. 直接决定是否闪退、死循环、跨场景串值或资产误操作的状态机边界（如作用域隔离与所有权回滚、重连至多触发一次、非法难度降级）；
  2. 跨版本持久化序列化与异常恢复（如 64 位 ID 序列化、损坏 JSON 容错、旧脏键清洗、跨账号隔离）；
  3. 复杂纯计算/策略决策内核（如目标分组、路径/出牌求解器）。
- **日常默认验收链路**：`.\scripts\preflight.ps1 -ModId <ModId> -CheckLogs`（一键串行版本一致性、旧版配置/权限兼容速览、Release 0 警告编译、包审查、`apcsm check`/`verify`、纯逻辑回归与游戏日志抽查）。

---

## 5. 包体积收束与图片资源规范

1. **开发逻辑与依赖收束**：`.csproj` 中所有游戏与 SDK `<Reference>` 必须设置 `<Private>false</Private>`，严禁把游戏/SDK DLL 打进分发包；非必要不引入第三方 NuGet；打包产物中严禁出现可执行脚本（`.exe`/`.bat`/`.ps1`/`.sh`）与运行态/调试垃圾文件（`state.json`/`session.json`/`*.log`）。
2. **图片资源下采样**：模组图标、界面贴图或封面图建议控制在 **`≤ 512×512`** 且 **`≤ 256 KB`**；高分原图钩子仅告警不静默改动，可按需使用 `.\scripts\downsample-image.ps1 -InputPath path\to\image.png -MaxDimension 512`。

---

## 6. 开发脚手架、发版工作流与提交门禁

- **默认分支与 Worktree 隔离**：除纯只读调研或明确指定在当前分支修改外，新 Mod、功能迭代、Bugfix 与基建改造默认从最新 `main` 切分支（`feat/`、`fix/`、`chore/`、`docs/`），不在 `main` 上直接堆叠未完成开发；若主工作区存在未提交改动、当前不在 `main` 或需多任务并行，统一在仓库内 `.worktree/<slug>/`（单层目录名，不含 `/`）创建隔离 worktree（已加入 `.gitignore`，编译与脚本自动复用主仓 `local.props` / `refs/`），合入 `main` 后及时 `git worktree remove` 并清理临时分支。
- **唯一真源与版本四处一致**：版本号、名称、权限与平台以 `mods/<ModId>/AssemblyInfo.cs` 为准，且须与 `<ModId>.csproj`（`<Version>`）、`ModEntry.Version`、`<ModId>.json` 保持完全一致；改动后运行 `apcsm sync mods\<ModId>` 同步 sidecar 与 `config.json`（修改既有默认值时可用 `preflight.ps1 -ResetConfig` 重建）。
- **发版与 Forge 投稿流程（按需读取）**：正式发版、玩家文案分级审改、发版档案 `docs/releases/<ModId>/`（`release.json` + 纯文本市场说明 `description.txt` + 封面与外链素材清单）、Forge 网页投稿（含 GitHub 登录态复用、查上一版审核意见、保护线上既有简介不覆盖）与代理排障，详见 [docs/RELEASE-WORKFLOW.md](docs/RELEASE-WORKFLOW.md)。
- **高频快捷命令**：
  - 创建隔离开发 worktree：`git worktree add -b <feat|fix|chore>/<slug> .worktree/<slug> main`（合入后 `git worktree remove .worktree/<slug>`）
  - 核验游戏 Runtime IL / 调用点：`.\scripts\inspect-runtime.ps1 -Type <类型> [-Method <方法>]` / `-Callers <成员>`
  - 新建模组骨架（自动对齐本机 `refs/sdk` 基线）：`.\scripts\new-mod.ps1 -ModId <ModId> -Name "<中文名>"`
  - 纯逻辑关键链路回归：`.\scripts\test-logic.ps1 [-Mods <ModId>]`
  - 发版/投稿前一键体检：`.\scripts\preflight.ps1 -ModId <ModId> [-ResetConfig] [-CoverPath <封面图>] [-CheckLogs]`
- **Git Hooks 门禁（首次克隆或换机执行一次 `.\scripts\setup-hooks.ps1`）**：
  - `pre-commit`（< 2 秒）：仅扫暂存区，负责隐私/路径/凭据阻断、禁入二进制拦截、四处版本号一致性、统一能力-权限矩阵核对（`Network`/`GameActions`/`SpeedHack` 阻断，`Input`/`FileWrite`/`Camera` 提醒）、sidecar 同步校验、`.csproj` `<Private>false</Private>`、`PopulateDefaults` 漏调 `SaveIfDirty()` 提醒及高危模式/高分图片提示。
  - `pre-push`（仅针对本次推送涉及的模组；改全局构建脚本时仅检提交树内已入库模组）：自动执行 `build-mod.ps1`（含标准 `/` ZIP 打包与 `check-package.ps1`）+ `apcsm check` + `apcsm verify`。
  - 遇到钩子拦截须排查根因，禁止使用 `--no-verify` 绕过。

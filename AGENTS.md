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

## 2. 风险行为 Review 清单（重点防闪退与误伤玩家体验）

凡涉及修改游戏状态、读取敏感数据或发送上行请求，改动前与评审时必须逐条自检：

1. **权限最小化且与代码严格一致**
   - `ModPermission.Network` **仅用于外部网络请求**（`UnityWebRequest` 等）；不连外网绝不声明 `Network`。
   - 调用游戏自带 RPC 使用 `ModPermission.GameActions`；仅读写模组自身目录用 `ModPermission.FileWrite`。
   - 凡涉及外网请求，必须在模组说明中明确披露用途、目标域名并提供关闭开关。
2. **严控资产与敏感操作**
   - 涉及货币消耗、商店购买、抽卡、踢人、解散房间等敏感 C2S RPC 时，必须经明确需求确认与显式防误触保护，禁止静默自动触发。
3. **身份、场景与模式隔离**
   - 观战、回放模式下禁止污染玩家日常记录或发送房间操作；
   - 房主与队员权限区分清晰，非房主不越权改房；
   - 持久化状态涉及账号关联时校验 `playerId`，避免同机跨账号串状态；
   - 切场、结算、退房与重连判定以权威 `SceneType` / ID / 枚举为准，严禁单排误触发组队回房或被踢/主动退出后反复拉回；
   - 联机玩法严禁与 `SinglePlayer.*` 混用；自动化代打类模组仅限本地自用，禁止投稿至 Forge 公共工坊。
4. **防闪退安全降级与引擎高频坑**
   - 限定地图、已下线活动、未解锁难度或损坏的本地 JSON，一律安全回退到游戏默认值，禁止未捕获异常导致闪退或卡界面；
   - 加载游戏 Addressables 贴图（如怪物立绘）必须通过 `UIObjectFactory.NewObject(ObjectType.Loader)` / `UI.TextureLoader`，严禁用裸 `new GLoader()`（会渲染空白）；模组自有 `NTexture` 则用基础 `GLoader` 并在销毁前显式置空 `texture = null`。
5. **性能与生命周期收束**
   - 优先事件驱动（`GameEvents`、`UIManager` 信号、`Core.Scene.SceneManager.inst.currentType.AddListener`），避免无意义的 `OnUpdate()` 高频轮询与每帧反射；
   - **时序注意**：Unity `OnSceneLoaded`（含预加载 `PreLoadBattleSceneAsync`）可能早于官方 `SceneManager.currentType` 切换，跟踪战斗态必须订阅 `currentType.AddListener` 而非只在 `OnSceneLoaded` 读一次；
   - 重试逻辑必须设明确上限（如至多一次），杜绝死循环；
   - 自建原生资源、协程、句柄与后台线程须在切场与 `ModBase.OnUnload()` 时释放；`OnConfigChanged()` 关闭 `enabled` 开关时必须即时清理活动会话并撤销/恢复原版效果。
6. **隐私与凭据零入库**
   - 严禁提交本机绝对路径（如 `C:\Users\<name>\...`）、`local.props`、运行态文件（`state.json`、`session.json`）、账号凭据（`account.auth`/`account.key`）、观战码 `watchCode` 或任何平台 Token（`fhy_*`、`ghp_*`）。

---

## 3. Test 约束（严守关键链路原则，防止测试膨胀）

本仓库为游戏热更模组项目，游戏运行时交互高度依赖 Unity / IL2CPP 环境，堆砌大量 mock 单元测试收益极低且维护成本高：

- **默认不要求新增自动化测试**：纯事件胶水、UI 字段读取、配置声明等代码**禁止**为了凑覆盖率编写 mock 单测，也**禁止**为了可测性对生产代码做无意义的接口拆分或过度重构。
- **仅允许针对以下 3 类高价值纯逻辑关键链路编写轻量测试**（零 Unity 依赖）：
  1. 直接决定是否闪退、死循环或资产误操作的状态机边界（如重连至多触发一次、被踢/主动退出熔断、非法难度降级）；
  2. 跨版本持久化序列化与异常恢复（如 64 位 ID 序列化、损坏 JSON 容错、跨账号隔离）；
  3. 复杂纯计算/策略决策内核（如单人模式的路径/出牌求解器）。
- **日常默认验收链路**：`.\scripts\preflight.ps1 -ModId <ModId> -CheckLogs`（一键串行版本一致性、Release 0 警告编译、包审查与默认配置摘要、`apcsm check`/`verify`、零框架纯逻辑回归 `scripts/test-logic.ps1` 与最近游戏日志抽查）。

---

## 4. 包体积收束与图片资源规范

包体积控制聚焦两个根因，不堆复杂规则：

1. **开发逻辑与依赖收束**
   - `.csproj` 中所有游戏与 SDK `<Reference>` 必须设置 `<Private>false</Private>`，严禁把 `AstralParty.Runtime.dll`、`CesiumLoader.SDK.dll`、`UnityEngine.*.dll` 等打进分发包；
   - 非必要不引入第三方 NuGet 包；打包产物中严禁出现可执行脚本（`.exe`/`.bat`/`.ps1`/`.sh`）与运行态/调试垃圾文件（`state.json`、`session.json`、`*.log`）。
2. **图片资源下采样**
   - 模组图标、界面贴图或封面图建议控制在 **`≤ 512×512`** 且 **`≤ 256 KB`**；
   - 若引入高分辨率原图，钩子与打包审查会告警提示（不静默改动原图），建议先截图裁剪局部，或使用可选工具按需下采样：
     ```powershell
     .\scripts\downsample-image.ps1 -InputPath path\to\image.png -MaxDimension 512
     ```

---

## 5. 开发脚手架、发版体检与提交门禁

- **唯一真源与版本四处一致**：版本号、名称、权限与平台以 `mods/<ModId>/AssemblyInfo.cs` 为准，且须与 `<ModId>.csproj`（`<Version>`）、`ModEntry.Version`、`<ModId>.json` 保持完全一致；改动后运行 `apcsm sync mods\<ModId>` 同步 sidecar 与 `config.json`（注意 `apcsm sync` 会保留既有 `config.json` 值，修改默认值后须核对包审查摘要）。
- **玩家文案风格**：`config.json` 与模组 `README.md` 面向玩家撰写，追求简短直白、自然生动，避免在玩家文档中堆砌底层 RPC / 类名等工程汇报术语。
- **Forge 网页投稿登录提示**：向 Forge 工坊（`https://forge.hiynet.com/submit`）投稿时若页面显示未登录，可先尝试点击右上角「登录」→「GitHub」以尝试复用浏览器既有 GitHub 登录态；若仍需账号密码/二次验证再暂停交由用户手动完成（严禁在仓库中保存任何登录态、Cookie 或 Token）。
- **高频快捷命令**：
  - 新建模组骨架：`.\scripts\new-mod.ps1 -ModId <ModId> -Name "<中文名>"`
  - 纯逻辑关键链路回归：`.\scripts\test-logic.ps1`
  - 发版/投稿前一键体检：`.\scripts\preflight.ps1 -ModId <ModId> [-CoverPath <封面图>] [-CheckLogs]`
- **Git Hooks 门禁（首次克隆或换机执行一次）**：
  ```powershell
  .\scripts\setup-hooks.ps1
  ```
  - `pre-commit`（< 2 秒）：仅扫暂存区，负责隐私/路径/凭据阻断、禁入二进制拦截、四处版本号一致性、`Network`/`GameActions` 权限与源码一致性、sidecar 同步校验、`.csproj` `<Private>false</Private>` 检查、高危模式/引擎踩坑/测试新增/高分图片提醒。
  - `pre-push`（仅针对本次推送涉及的模组）：自动执行 `build-mod.ps1`（含 `Release` 编译与分发包审查）+ `apcsm check` + `apcsm verify`。
  - 遇到钩子拦截须排查根因，禁止使用 `--no-verify` 绕过。

# AstralParty Mods 设计契约与对抗式 CR 清单

本清单面向**设计评审与独立视角 Code Review** 按需读取，避免把长细则塞进 `AGENTS.md` 稀释日常上下文。

---

## 一、什么时候必须走独立视角 CR

| 改动类型 | 要求 |
| --- | --- |
| 文案 / README / 图标与纯样式微调 / 无副作用的只读展示小改 | 自检 + `preflight.ps1` 即可，免独立 CR |
| **新 Mod 首发 / 修改游戏共享状态或池化 UI / 新增或改 C2S RPC / 改持久化结构 / 修线上体验 Bug** | **必须独立视角 CR**（新会话、fork 或独立子代理），逐项对照下方 6 维清单并用 `scripts/inspect-runtime.ps1` 核验宿主 IL |

**核心原则（反盲从）**：审查者不得只看注释或作者推导，凡涉及游戏内部状态机、配置表字段、UI 禁用条件与事件派发顺序的假设，一律以 `AstralParty.Runtime.dll` 真实 IL 为准。

---

## 二、动工前 4 行轻设计契约（写代码前先答清）

凡触及写游戏共享状态、改 UI、拦截输入或发 C2S RPC 的改动，开工前先明确以下 4 行：

1. **写入面**：会改哪些游戏单例/组件/对象池、写哪些本地文件、发哪些 C2S RPC？
2. **白名单生效域**：只在什么 `SceneType × 面板 × 模式 × 身份` 下生效？离开或异步延迟回包如何收尾？
3. **可逆性**：`enabled=false` 启动、热重载关总开关/子开关、`OnUnload()` 时如何精确还原且不误伤玩家手改？
4. **宿主真源**：关键判定与时序对应的游戏类/方法是什么（是否已用 `inspect-runtime.ps1` 核过 IL）？

---

## 三、6 维对抗式 CR 清单

### 1. 作用域隔离与非侵入性
- [ ] 是否使用**白名单生效域**而非黑名单打补丁？（假设游戏下个版本新增一个单人/活动模式，会不会被串值？）
- [ ] 是否覆盖所有离场路径？（含 `UIManager.ReturnToLastPanel` 返回栈、直接回主页、切场景、切账号、断线重连）
- [ ] 异步 S2C 回调、延迟任务、协程恢复时，是否**二次校验当前仍处于目标作用域**？
- [ ] 涉及 FairyGUI `GList` / 对象池复用项时，是否采用独立旁路挂载，或在每次渲染与关闭时完整重置所有改过的属性？
- [ ] 是否避免独占式覆写原版或其他 Mod 回调（如 `onClick.Set` 改为 `Add`/`Remove`，不破坏原节点命名与层级）？

### 2. 可逆性与生命周期
- [ ] `config.json` 中 `enabled: false` 时启动，是否做到**零 RPC / UI / 输入事件挂载**？
- [ ] 热重载关闭 `enabled`、关闭**单个子功能开关**或 `OnUnload()` 时，是否立即撤销所有运行态副作用并释放自建 `NTexture` / `GObject` / 协程 / 订阅？
- [ ] 原地改过游戏共享字段时，回滚是否按**字段级所有权**判定（仅还原仍等于本 Mod 写入的值，不误清玩家同会话手动修改）？
- [ ] 重复开关面板或重复触发热重载时，监听订阅是否有去重（如 `ReferenceEquals`），不会重复叠加触发？

### 3. 宿主真源对齐（IL 实证）
- [ ] 每一个前置校验（可编辑性、模式过滤、解锁状态、房主/队长、未开匹态）是否均已核对 `AstralParty.Runtime.dll` 对应方法 IL？
- [ ] **双边平衡检查**：
  - 会不会**过松**（在选框锁死/不可编辑/未解锁时误注入或误发 RPC）？
  - 会不会**过严**（凭字段名臆断门槛，如对所有匹配入口套用仅给 PVP 用的标志位，导致特定合法模式复用失败）？
- [ ] 运行时是否优先调游戏原生判定 API 为第一真源，而非用硬编码枚举抢先短路？
- [ ] 单个非关键外部依赖异常（如 `ServerTime` 暂不可用）时，是否安全降级而非一刀切导致整个模组静默罢工？

### 4. 风险与异常场景矩阵
- [ ] **模式隔离**：单人训练（`PracticePvp`/`PracticePve`）、战役（`Campaign`）、新手教学、英雄试玩、吉星小镇（`SinglePlayer.*`）是否互不串扰？
- [ ] **身份与旁观隔离**：观战（`PlayerIsWatcher`）、回放（`IsReplay`）、非房主/非队长是否绝不误写记录或越权发 RPC？
- [ ] **跨账号与未解锁降级**：同机切换小号（未解锁高难度、无对应角色/地图）或限定活动下线时，是否安全回退游戏默认而不报错/闪退？
- [ ] **权威状态流转**：持久化与核心状态迁移是否以权威 S2C 为准，而非客户端点击按钮后的乐观假设？
- [ ] **异常输入容错**：损坏 JSON、空文件、超出 53 位精度的 64 位 ID、非法配置值（负数、非法色值、`NaN`/`Infinity`）是否安全降级？

### 5. 反风暴、性能与红线
- [ ] **零轮询检查**：是否避免无意义的 `OnUpdate()`、每帧反射与 `Thread.Sleep`？确需 `OnUpdate()` 时是否有明确活跃态门控？
- [ ] **RPC 防风暴**：全部 `Request*C2S` / `Send*C2S` 是否能静态证明**不会回流递归、无无限重试**，且带有单次封顶与状态门控？
- [ ] **写盘与日志节制**：`Save()` 是否仅在 `dirty == true` 时落盘，绝不在切页/刷列表/高频回调中反复写盘或刷日志？
- [ ] **外网与敏感操作**：无外网绝不声明 `Network`；绝无隐藏上报/埋点；货币/购买/抽卡/踢人/解散类 RPC 绝不静默自动触发。
- [ ] **HybridCLR 红线**：`apcsm check` 0 警告，无 `CESIUM001`~`CESIUM006` 违规，`.csproj` 全 `<Private>false</Private>`。

### 6. 版本与配置兼容
- [ ] `ModId` / 程序集名是否保持不变（改名会导致双份安装丢配置）？
- [ ] `OnInitialize()` 与 `OnConfigChanged()` 是否均调用了 `PopulateDefaults → SaveIfDirty → LoadFrom`？
- [ ] 对比上一版本：`config.json` 是否删键或改类型？`state.json` `schemaVersion` 升级是否兼容旧文件并清洗历史脏键？`sdkVersion` / `permissions` 变化是否必要且已在说明中体现？

---

## 四、5 条通用防御性开发标准（跨模组能力域）

凡涉及以下能力域的代码，审查时统一按通用机制核对（不靠单点特判打补丁）：

1. **时钟源标准**：明确区分「游戏逻辑时间（`Time.deltaTime`）」「视觉动画时间（`Time.unscaledDeltaTime`，注意会被加载器原生变速缩放）」与「现实挂钟时间（`DateTime.UtcNow`）」。凡重试冷却、超时熔断、节流窗口等保护性计时器，一律使用 `DateTime.UtcNow` 并处理系统时钟回拨。
2. **原生资源所有权标准**：凡 Mod 自建的 Unity / FairyGUI 原生对象（`Texture2D`、`NTexture`、`GameObject`、`Canvas`、`Material`、`AudioClip`），必须明确归属并在 `Dispose()`、`OnUnload()` 或关闭 `enabled` 时先解绑渲染引用再显式销毁底层原生句柄，禁止轻信包装类默认 `Unload()`。
3. **输入与帧序标准**：区分 `Update` 与 `LateUpdate` 时序差异，不用滞后刷新的 UI 缓存字段做实时输入门控；跨 Windows / Android 必须同时收敛窗口失焦、多屏出界与系统手势中断导致的残留状态。
4. **高频异常熔断标准**：`OnUpdate()`、事件回调与轮询路径中的外部/反射调用禁止裸 `catch` 静默每帧重抛，必须具备「单次告警 + 熔断或退避上限 + 热重载复位」。
5. **配置边界容错标准**：全部数值与路径类配置项在加载边界完成一次性归一化与钳位（拦截 `NaN`/`Infinity`/越界/非法路径字符并回退各字段默认值），不把未清洗输入带入业务或几何计算。

---

## 五、已知宿主引擎高频坑索引（IL 实锤）

| 宿主机制 / API | 真实行为（实踩坑） | 正确做法 |
| --- | --- | --- |
| `UIManager.ReturnToLastPanel` | 只调 `Close()` + `Show()`，**不派发 `UIManager.signal.showPanel`** | 对白名单面板同时挂 `IBasePanel.onShown` 与 `onClose` |
| `OnSceneLoaded` / 预加载 | 可能早于官方 `SceneManager.currentType` 切换 | 跟踪战斗态订阅 `Core.Scene.SceneManager.inst.currentType.AddListener` |
| `RoomDefaultSetting` + `TrainingLevel` | 单人训练复读全局 `RoomDefaultSetting`，但 `TouchableStatus()` 对 `IsPractice` 返回 `false` 锁死选框 | 严格白名单作用域，离开 `RoomListPanel` 即刻回滚 `Room*` 注入 |
| `GameModeInfoConfigure.IsMatch` | 仅用于 PVP 匹配模式列表；`OpenMatchPVE` / `OpenMatchMutatorPve` 不查 `IsMatch` | 通用匹配合法性对齐 `MatchData.GetMatchMode((MapModeType)mode) != 0` |
| `RoomDefaultSetting.GetRoomDifficultyIndex` | 不校验难度解锁态，`UpdateDifficultyContent` 会把未解锁难度一并放进列表 | 自定义房注入难度前校验 `RoomLogic.IsVailDifficulty(difficulty)` |
| FairyGUI 游戏贴图加载 | 裸 `new GLoader()` 加载游戏 Addressables 贴图会渲染空白 | 游戏贴图用 `UIObjectFactory.NewObject(ObjectType.Loader)` / `UI.TextureLoader`；自有 `NTexture` 销毁前置空 `texture = null` |
| FairyGUI TMP 字体描边 | 原地加大 TMP SDF `stroke` 易糊字且污染池化控件 | 独立挂载 `GTextField` 或先 `CopyFrom` 并控制描边宽 |
| `CesiumLoader` 原生变速（SpeedHack） | 底层挂钩单调时钟，开启变速时会**同步放大 `Time.unscaledDeltaTime`** | 重试冷却、静置超时、防风暴节流一律改用 `DateTime.UtcNow` 并防时钟回拨 |
| `AssetGateway.CreateNTexture` | 返回的 `NTexture` 默认 `DestroyMethod.None`，`Dispose()/Unload()` 不销毁底层 `Texture2D`；高版本重载受 `SdkVersion` 约束 | 卸载前保存 `nativeTexture` 引用，先解绑再 `Dispose()` + `UnityEngine.Object.Destroy(nativeTex)`；确认 `SdkVersion` 覆盖所调重载 |
| `WidgetService.Canvas` | 默认同时挂载 `CanvasScaler(ScaleWithScreenSize, 1920×1080)` 与 `GraphicRaycaster` | 纯穿透浮层应销毁 `GraphicRaycaster`，且严禁将物理 `Screen.width/height` 混入缩放 Canvas 坐标 |
| `FairyGUI.Stage` 指针状态 | `UpdateTouchPosition` 遇左/下负坐标直接 `ret` 冻结旧点；`Stage._touchCount` 直到 `LateUpdate` 才刷新且手势中断可泄漏卡死；`Stage.get_inst()` 判空会懒创建舞台 | 桌面优先读 `UnityEngine.Input.mousePosition`、触屏优先读 `Input.touchCount`（仅反射失败时降级 Stage）；访问前先反射读 `Stage._inst` 判空 |
| `SimpleSingletonProvider<T>.inst` | `SceneManager.inst`、`GameLogicManager.inst` 在 `_inst == null` 时会自动 `Activator.CreateInstance()` + `InstanceInit()` 提前构造宿主单例 | 访问前须先判 `SceneManager.hasInstance` / `GameLogicManager.hasInstance`（纯只读 `_inst != null`）；普通静态字段如 `BattleSceneController.inst` 直接判空即可 |
| `UnityEngine.Object` fake-null 与 `try/catch` | `ReferenceEquals(obj, null)` 检不出已销毁 Unity 对象的 fake-null；而在 `try/catch` 内直写 Unity 运算符/调用又易触碰 HybridCLR 隔离红线 | 所有 Unity 真/假空检查（`!= null`）与 ECall 统一隔离到 `[MethodImpl(MethodImplOptions.NoInlining)]` 独立辅助方法中 |
| `CesiumLoader.Bootstrap` 加载方式 | `File.ReadAllBytes` 载入内存不锁文件；运行中禁用/删除 Mod 须重启游戏才卸载 | 模组内热重载 `enabled=false` 做到即时回滚停用，并在 README 提示卸载需重启 |

---

## 六、标准 CR 输出模板（保持高信噪比）

独立 CR 完成后按以下 5 块输出，不写无增量铺垫：

1. **总体结论**：通过 / 有条件通过 / 阻断（一句话总结核心风险）。
2. **红线与反风暴检查**：`apcsm check`、权限/版本/包体、轮询与 RPC 回流核验结论。
3. **问题清单（按 `P1 阻断 / P2 建议修 / P3 边界优化` 分级）**：每条必须包含「代码行号 + 宿主 IL 证据 + 触发场景 + 最小改法」。
4. **升级兼容性结论**：`config.json` / `state.json` / `sdkVersion` / `permissions` 相对上一版是否无缝兼容。
5. **已验证项与未验证项**：明确区分静态/单测实证与尚未做的实机验证。

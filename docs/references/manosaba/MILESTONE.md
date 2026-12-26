# 阶段推进节点归档：橘雪莉 ＆ 远野汉娜论破动画（Milestone 4.2 — 四套前景立绘斜向光影/额影高阶塑形全量 `28/28 PASS` ＆ `manosaba-cutin-style` Skill `v12.0` 固化）

- **当前分支**：`feat/manosaba-sherry-hanna`（独立 `git worktree`，基于最新 `main` 零冲突 rebase）
- **节点状态**：**已完成远野汉娜（`305`）与橘雪莉（`306`）全套 4 张前景立绘的「5 部位区域衔接精修 + `90°±25°` 镜像斜向戏剧光影劈面 + 艾玛式冷灰紫额发投影」全链路收口（全套四图首次达成 `7/7` 自动门禁 `28/28` 全绿、`AlphaDiff = 0 px`），以及 `manosaba-cutin-style` Skill `v12.0`（含 `sculpt-diagonal-lighting.ps1` 与三合一诊断脚本 `audit-style-perception.ps1`）全量沉淀**。

---

## 1. 本节点已完成并锁定事项

### 1.1 角色设定与原始无损立绘归档（完成）
- 已确认联动角色真源：**远野汉娜**（囚犯编号 `668` / `HeroId = 305`）、**橘雪莉**（囚犯编号 `667` / `HeroId = 306`）；
- 已从《魔法少女的魔女审判》官方 `8192×8192` 分件图集无损提取并精选 12 张核心参考图与全量手臂/表情差分表，归档于 `sherry/` 与 `hanna/`；
- 已建立防跑偏穿搭锚点清单（见 [DESIGN-SPEC.md](DESIGN-SPEC.md) 第 2 节）。

### 1.2 同构彩绘玻璃背景资产定稿（完成 ＆ 已验收）
- 沿用艾玛/希罗像素级一致的大剑玫瑰轮廓、符文边框与 `001→002→003`（`6,076 px` 崩缺）裂纹遮罩，采用 **OKLab 7 段语义色域向量插值**（避免蓝↔金互补色杂边，保证切帧 0 像素抖动）；
- 产出并定稿 16 张即插即用运行态贴图（`backgrounds/sherry/` 与 `backgrounds/hanna/` 各 8 张），并已通过 25fps 四角色同步动画模拟验收；
- 推荐着色常量（`BgEdge` / `GlassLumTint` / `LumTint` / `SparkleTint`）与可无损复现 `2048×883` 母版的 OKLab 锚点表见 [backgrounds/README.md](backgrounds/README.md)。

### 1.3 日常立绘 vs 论破立绘画风特征差实测（完成）
通过并排实测艾玛/希罗日常立绘与论破立绘（见 `poses/previews/daily_vs_cutin_delta.jpg`），锁定 5 项定量画风跃迁目标（$\Delta_{\text{Daily} \to \text{CutIn}}$）：
1. **饱和度暴涨 `+84% ~ +123%`**（日常 `MeanS=0.22~0.38` → 论破 `0.49~0.70`，高饱和像素增 `4.5×~17×`）；
2. **深暗区净增 `+28%`**（`Y<0.12` 占比大幅抬升，强烈压沉服饰反衬高亮面庞与发光双眸）；
3. **暗部主题色染色**（日常冷灰蓝 `RGB(20,25,34)` → 论破深主题彩影，雪莉目标深钴蓝墨影+琥珀边光，汉娜目标深森墨绿墨影+香槟白金边光）；
4. **块面化去碎线**（`EdgeEnergy` 下降 `-22% ~ -25%`，叠加柔和纸纹与眼部微光）；
5. **广角强透视动态构图** + 右侧玫瑰圆徽避让区（`65%~85% X` 留空）。

### 1.4 四套前景控制骨架正式定稿（V4 / V4.1 收口版，已验收）

经过四轮迭代与原版艾玛/希罗同屏严审，最终收口 4 套**景别统一、左右镜像对称（艾玛 ↗ ↔ 希罗 ↖ ｜ 雪莉 ↗ ↔ 汉娜 ↖）、双态同剪影联动、右侧彩绘玫瑰全零遮挡**的前景初稿控制骨架：

![四套最终定稿前景骨架叠加真实彩绘玻璃总览](poses/previews/locked_4poses_on_glass.jpg)

![普通闪避四角色景别与左右对称同屏对照](poses/previews/all4_lr_symmetry_dodge.jpg)

![闪避反击四角色景别与左右对称同屏对照](poses/previews/all4_lr_symmetry_counter.jpg)

| 角色 | 触发状态 | 锁定版本 | 归档控制底图 | 核心动作与精绘注意事项 |
| :--- | :--- | :---: | :--- | :--- |
| **橘雪莉** (`306`) | 普通闪避 | **`V4` (↗)** | [poses/sherry_dodge_v4.jpg](poses/sherry_dodge_v4.jpg) | 对齐艾玛 `~3.8` 头身膝上中近景（头部占比 `~27%`）：斜右上轻盈浮空体态、俏皮轻笑俯视、左手轻按白鸽贝雷帽檐、右手胸腰侧紧凑持丝带放大镜、黑斗篷大弧度翻飞、自然微曲浮空双腿（裁切至小腿中段，**右黑过膝袜 / 左光腿**，无扫帚感与大鞋底）；精绘时扩至 `1:1`/`4:3` 留白补齐最左侧斗篷尖端 |
| **橘雪莉** (`306`) | 闪避反击 | **`V4` (↗)** | [poses/sherry_counter_v4.jpg](poses/sherry_counter_v4.jpg) | 与闪避 V4 100% 同体态与中近景裁切（`1:1` 扩边定稿）：完整保留原 V4 狂气明朗大笑、右手大透视「指枪（Bang!）」、自然微曲浮空双腿与白翼挎包，并已完成**左手分层肩披风拎外缘零穿模修复**与**左翼斗篷完整收尖补全** |
| **远野汉娜** (`305`) | 普通闪避 | **`V4` (↖)** | [poses/hanna_dodge_v4.jpg](poses/hanna_dodge_v4.jpg) | 对齐希罗 `~3.8` 头身裙摆中近景（裁切至玫瑰裙摆底边，无硬腿线）：斜左上重心 + 微仰视半阖眼高冷俯瞰；**右手（画面左）优雅斜托左肘、左手（画面右）持非折叠双层纯白尖瓣羽扇（带横向叶藤，无折扇褶骨）半遮下半脸**；严格保持软帽左侧小羽翼 + 右侧白百合（**无腰后大翅膀**） |
| **远野汉娜** (`305`) | 闪避反击 | **`V4.1` (↖)** | [poses/hanna_counter_v4_1.jpg](poses/hanna_counter_v4_1.jpg) | 与闪避 V4 100% 同轮廓剪影联动（复刻希罗 `001↔003` 同构感）：精致傲气大小姐斥责表情、**右手优雅略微叉腰**、**左手顺势将双层纯白尖瓣羽扇沿视口 Z 轴约 `18°` 纵深夹角朝镜头 3D 前刺**（近大远小透视，不横向平展，零遮挡右侧金色玫瑰） |

### 1.5 生图工艺路线结论（达成共识）
- **不建议自训 LoRA**：全游戏论破画风原图仅艾玛/希罗共 3 组不重复姿态、雪莉/汉娜日常立绘亦仅单一正面视角，强训 LoRA 极易过拟合串色且投入产出比极低；
- **主推路线 A（三阶段解耦）**：
  1. **构图控制**：直接采用 `poses/` 下 4 张已锁定的白底透视骨架图作为结构蓝图；
  2. **原生多图条件精绘与局部 Edit**：将「锁定骨架 + `sherry/`/`hanna/` 官方无损穿搭图 + 艾玛/希罗论破画风锚点图」联合输入，针对白鸽帽、放大镜、白玫瑰裙摆、白羽扇等细节做定点 Edit 精修；
  3. **程序化风格校准与衍生层**：高精度抠图去边 → 按实测 $\Delta_{\text{Daily}\to\text{CutIn}}$ 校准饱和度/暗部主题染色/微颗粒/眼部微光 → 从 Alpha 自动生成像素级贴合的独立 `*_lum.png` 与 `*_shadow.png`；
- **可选润色兜底**：若试产样张构图与穿搭均达标但日漫笔触偏平滑，可在本机 `RTX 5060 Ti 8GB` 接 Illustrious-XL 低重绘（`denoise 0.25~0.35`）轻刷纯正日漫线稿。

---

## 2. Milestone 2（阶段 1 + 2 PoC 试产复盘，已归档）

已完成「橘雪莉·闪避反击」云端 Route A 首轮 PoC 试产与 400% 笔触/实机渲染管线验证，产物与复盘归档于 [poc/README.md](poc/README.md)：
- **已跑通管线**：200% 原版笔触锚点板（`poc/previews/style_anatomy_sheet.jpg`）、高精度纯白底去边抠图、`*_lum`/`*_shadow` 自动派生、以及 10 层 `CutInTimelineEvaluator` 实机同屏对照（`poc/previews/ema_sherry_hiro_in_scene_v6.jpg`）；
- **核心复盘结论**：
  - `v3`（[poc/sherry_counter_poc_v3_pose_faithful.png](poc/sherry_counter_poc_v3_pose_faithful.png)）忠实还原了 V4 锁定线稿的微仰角凌空动势与狂气笑脸，但受外源日漫线稿强锚定导致画风偏普通赛璐璐且继承了左手穿模；
  - `v6`（[poc/sherry_counter_poc_v6_official_dna.png](poc/sherry_counter_poc_v6_official_dna.png)）撤除外源线稿后根治了左手穿模并还原了官图五官/穿搭，但因失去线稿约束被 `sherry_01_normal` 拉回「日常立绘正面站姿与平淡微笑」，偏离原定 V4 动态线稿且论破戏剧光影张力仍弱于 `ema_003`/`hiro_003`。

---

## 3. Milestone 3（远野汉娜双姿态最终锁定 ＆ `manosaba-cutin-style` Skill `v10.1` 固化，已验收）

经过 Stage 5.1–13 的系统化色块取证、Native-2K（`1472×2048`/`1556×2048`）原版眼部真源提取与细节收口，正式**最终锁定远野汉娜全套双姿态前景立绘**（无需再修改），并将全部高复用工艺沉淀为仓库 Skill `v10.1`：

### 3.1 远野汉娜·闪避反击（`hanna_003_counter`, 最终锁定）
- **归档入口**：[portraits/README.md](portraits/README.md)（主资产 [portraits/hanna/hanna_003_counter.png](portraits/hanna/hanna_003_counter.png) + 派生 `*_lum.png` / `*_shadow.png`）；
- **核心收口**：
  1. **~3.5 头身统一 3/4 侧身 ＆ 四大定量 HSV 色块规律**：森绿×香槟金双色域聚拢（零杂蓝）、翡翠头发闭塞色块、中间调 `23.7%`、`SpotRatio = 2.23×`、`Skin(R-B) = 17.2`、`Face Luma = 222.0 / P50 = 229 / PureWhite = 0.1%`；
  2. **`E1` 原生 2K 原画师真实眼眶笔触移植**：彻底摒弃程序化圆环与噪点喷雾，直接从解包原生 2K `RefuteCutIn_Ema_003.png` 剥离原画师真实粗糙干笔眼眶笔触并映射至汉娜森绿/浅翠绿，配合冷静灰蓝（`H=210°`）球面顶影与悬浮柔和翡翠椭圆瞳（零黑点）；
  3. **官方 `ArmR03/ArmR04` 同款紧凑厚实无折骨扇座**：通过物理拉近花瓣破除像素锁定，将原大三角扇托重做为手紧贴绿叶藤的平滑无折骨厚实米棕底座与掌指间宽扁平切梯形短柄尾。

### 3.2 远野汉娜·普通闪避（`hanna_002_dodge`, 最终锁定）
- **归档入口**：[portraits/hanna/hanna_002_dodge.png](portraits/hanna/hanna_002_dodge.png)（含 `*_lum.png` / `*_shadow.png`）；
- **核心收口**：
  1. **同源差分 0 px 共享裁切框**：与反击终稿严格共享 `768×917` 像素框，右手横托左肘、左手白莲瓣羽扇半遮口鼻、高冷半阖眼神态，服饰与剪影 100% 统一；
  2. **原生 2K 干笔半阖睫毛升级 + `E1` 真原画眼眶**：单独完成 1024 原生 2K 面部睫毛升级（彻底消除 270px 放大发糊与眼底脏灰）并同步套用 `E1` 原画笔触，实测 `SpotRatio = 2.33×`、`Mid = 22.1%`、`Skin(R-B) = 21.1`、`Face Luma = 223.1 / P50 = 229 / PureWhite = 0.7%`，纯白 `#FFFFFF` 抠图零黑边零残蓝。

### 3.3 `manosaba-cutin-style` Skill `v10.1` 固化
- 已将全部验证规律、实测数据表、`E1` 原生 2K 真原画眼眶笔触移植流程、配对姿态强制 2K 睫毛升级与物理破锁蓝图法完整沉淀至 [`.agents/skills/manosaba-cutin-style/SKILL.md`](../../../.agents/skills/manosaba-cutin-style/SKILL.md) 与 [`.agents/skills/manosaba-cutin-style/references/style-dna-metrics.md`](../../../.agents/skills/manosaba-cutin-style/references/style-dna-metrics.md)（含汉娜双姿态最终数据与雪莉预置配方）；
- 配套自动审计脚本 [`.agents/skills/manosaba-cutin-style/scripts/audit-cutin-style.ps1`](../../../.agents/skills/manosaba-cutin-style/scripts/audit-cutin-style.ps1) 支持 `Mid[0.3–0.7]` 与 `FlatInterior` 自动输出。

---

## 4. Milestone 3.5（橘雪莉双姿态 `~3.5` 头身 1A 终极线稿锁定，已验收）

- **定稿底图**：[poses/sherry_pair_35head_anatomy_locked.jpg](poses/sherry_pair_35head_anatomy_locked.jpg)（`1344×756`），镜像对称叠合复核见 [poses/previews/sherry_1a_locked_on_glass_vs_hanna.jpg](poses/previews/sherry_1a_locked_on_glass_vs_hanna.jpg)；
- **核心收口**：
  1. **3/4 仰角侧脸原位 0° 零偏转魔裁精修**：严格保留 ~32° 3/4 右偏仰角侧脸、左耳与下颌线神韵，仅原位高密修齐双眼透视与魔裁简约椭圆眼珠/浮心瞳、锐利挑眉与露单虎牙大笑（反击）及半阖眼俏皮坏笑（闪避），红青叠影实证轮廓 0° 零偏转；
  2. **四部位官方服饰拆解全量对齐**（对照游戏立绘、`ArmL`/`ArmR`、`pin_sherry` 与设定集）：
     - 头饰：左宽深色圆檐＋右格纹帽冠＋白鸽大白蝴蝶结＋条纹宝石胸花与珠链＋双右飘带＋右刘海双小蝴蝶结发夹＋左右双环麻花辫；
     - 上身与道具：单层前开式双宽白翻领飞翼黑斗篷（单白边＋双天使翼肩徽）＋小宝石领结与双白条水手领带＋双拱圆弧下摆马甲双横蝴蝶结＋单根左下襟包带配天使翼横款斜挎包＋四只手腕统一单扣翻折袖口＋放大镜镜框下深色宝石蝴蝶结；
     - 裙摆与衬裙：四宽幅双线苏格兰格纹开衩百褶裙（幅间深色三角倒褶）＋下摆醒目深色波浪荷叶黑衬裙；
     - 腿部与袜子：彻底去除旧版错误运动双条纹，右腿改为自黑衬裙下无缝延伸的纯深炭黑过膝袜，左腿修洁为自然纤细光腿；
  3. **普通闪避左手 1A 定稿**：在不改动官方不对称帽型与已锁死 3/4 侧脸的前提下，选定 **1A（指腹轻按格纹帽冠防风）** 替代旧版悬空捏珠链，双姿 100% 同源无遮挡冲突。

---

## 5. Milestone 4（橘雪莉 V4-H1 双姿态 `V2` 最终锁定 ＆ `manosaba-cutin-style` Skill `v10.2` 固化，已验收）

经由实际视觉对比，最终选定动态张力最强的 **V4 经典广角骨架 ＋ H1 帽型方案**（右斜深色圆檐自然契合 ~32° 侧仰头姿与普通闪避左手捏帽檐手势，替代 1A 备选线稿继续作为历史留档），全流程跑通 `v10.1` 管线并在 Stage 19 完成全维度 HSV 色彩逻辑、暗部深度、局部饱和度、闭塞上色与表面滤镜 Review 精修，正式**最终锁定橘雪莉全套双姿态前景立绘**：

### 5.1 橘雪莉·闪避反击 ＆ 普通闪避最终定稿（共享 `886×887` 零跳变像素框）
- **归档入口**：[portraits/README.md](portraits/README.md)（[portraits/sherry/sherry_003_counter.png](portraits/sherry/sherry_003_counter.png) ＋ [portraits/sherry/sherry_002_dodge.png](portraits/sherry/sherry_002_dodge.png) 及全套像素级 `*_lum.png` / `*_shadow.png`）；
- **核心收口**：
  1. **0 像素同源双态差分**：反击为广角前伸五指指枪＋拎斗篷＋张口单虎牙明朗大笑，普通闪避为左手五指轻捏 H1 右斜帽檐＋右手持深海军蓝铜宝石蝴蝶结银边放大镜＋自信半眯眼神与闭口小猫勾唇，右腿无缝全高过膝袜在两版间完全拉齐，严格共享 **`886×887`（`0 px` 漂移）**；
  2. **Stage 19 全维度 `V2` 色块与闭塞逻辑精修**：
     - **零艾玛串粉**：彻底清除受 `ema_003` 条件污染引入的发尾粉紫（头部粉区回归纯腮红/嘴部，`Violet` 降至 `1.1% / 0.5%`），并将白袖/领口/翻领阴影由艾玛粉紫（`R-G=+11.5`）校准回雪莉官方**冰天青表面滤镜**（普通闪避白衣 `B-R=+18.1, R-G=+0.1`）；
     - **纯正天青发色 ＋ 统一深钴蓝 Hair AO ＋ 睫毛闭塞小楔**：修正发色偏艾玛银白问题（头部蓝发区提升至 `23.7%–26.3%`），帽檐下/颈后/麻花辫内侧统一为深钴蓝平涂闭塞色块，并在蓝发刘海与深炭干笔上睫毛交叠窄缝处补入天青闭塞小楔；
     - **倒置 `S–V` 深海蓝宝石绒面暗部 ＋ 中调镂空**：消除左斗篷顶弧与帽冠暖褐灰雾，将深暗绒核 `Dk0[0–0.15]` 从 `17–20%` 压实至 **`32.7% / 35.9%`（`S=0.74`，98% 像素 `S≥0.45`）**，中调 `Mid[0.3–0.7]` 收敛至 **`22.3% / 21.0%`**，`SpotRatio` 达 **`3.37× / 3.95×`**；
  3. **`E1` 原生 2K 真原画眼眶（~32° 侧仰双态版）**：两版均完成原生 2K 干笔面部与睫毛精修，移植 `ema_003` 原画眼眶并映射至雪莉琥珀金（`H=45°→40°`）× 冷灰蓝靛球面顶影（`H=230°`）× 悬浮橘金椭圆瞳（`H=32°`），配合半眯眼 2px 连续深炭睫毛探测保护；
  4. **深绒暗色角色无孔 Alpha 1:1 迁移方案**：由无孔 `V1` 母版提取精确外轮廓与抬臂肘弯封闭背景洞 Alpha，再 1:1 迁移至加深后的 `V2` 深钴蓝绒 RGB，彻底杜绝深蓝斗篷触碰 `#0B1024` 背景容差穿孔，纯白 `#FFFFFF` 闪白帧验收零漏洞零毛刺。

### 5.2 `manosaba-cutin-style` Skill `v10.3` 固化（含官方规格贴边光晕/投影复现脚本）
- 已将雪莉全量实测指标、**蓝发角色防艾玛粉/紫串色安全律**、**深绒角色无孔 Alpha 1:1 迁移律**、**~32° 侧仰双态 `E1` 眼线倾斜校验规则**以及**官方规格紧光晕 `*_lum.png`（`dilate=5, blur=2×2, MeanA≈231`）＆ 锐投影 `*_shadow.png`（`blur=1×1, MeanA≈237–242`）生成规范**完整沉淀至 [`.agents/skills/manosaba-cutin-style/SKILL.md`](../../../.agents/skills/manosaba-cutin-style/SKILL.md) 与 [`.agents/skills/manosaba-cutin-style/references/style-dna-metrics.md`](../../../.agents/skills/manosaba-cutin-style/references/style-dna-metrics.md)；
- 新增可复用脚手架 [`.agents/skills/manosaba-cutin-style/scripts/build-lum-shadow.ps1`](../../../.agents/skills/manosaba-cutin-style/scripts/build-lum-shadow.ps1)，未来更新任一前景立绘主图后均可一键重算完全对齐原作艾玛/希罗形态的 `*_lum.png` / `*_shadow.png`（本次已用该脚本批量升级汉娜与雪莉全部 8 张衍生层并同步更新高饱和 `LumTint` 常量，4 张主立绘 PNG 零改动）。

### 5.3 Stage 21–23 五部位局部上色调研 ＆ 路线 A 全套四张统一衔接精修（`v11.2`）
- **原生 2K 五部位取证（Stage 21）**：按头部、上身皮肤/手、上身服饰、裙摆/腰部、下身/全局蒙层拆解官方 `ema_003` / `hiro_003`，提炼出 5 条区域衔接铁律（分区彩线＋下半身 `≤5%` 融线、刘海尖端透肤、手影＝袖影同色相桥接、白衣二阶平涂、自上而下大气蒙层＋底缘高饱和反光）；
- **全套四张零漂移精修（Stage 22–23 路线 A）**：在通过 Tier 1 两轮自检（双掩膜 `eyeTightProt`/`landmarkProt`、`maxNb` 哥特黑锚点、汉娜白蕾丝中性鼠尾草防绿白菜守卫）并经 Tier 2 `320×320` 盲测确认局部重绘会破坏设定波浪蕾丝后，将确定性 5 步精修封装为可复用脚本 [`.agents/skills/manosaba-cutin-style/scripts/polish-regional-seams.ps1`](../../../.agents/skills/manosaba-cutin-style/scripts/polish-regional-seams.ps1)，统一跑通汉娜与雪莉反击/闪避全套 4 张立绘（`AlphaDiff = 0 px`，`*_lum` / `*_shadow` 位级一致）：
  - **汉娜反击 / 闪避**：`HardEdge: 23.3%→18.6% / 22.7%→17.6%`（双 PASS）、`HeadBright: 54.1%→65.1% / 65.9%→78.5%`、`Z3 Waist Grad: 0.120→0.077`（持平 `Ema_003`）、裙底玫瑰 `Z4 Ink: 8.0%→4.0% / 7.8%→3.8%`、`PaperGrain` 降半至 `0.0035 / 0.0037`；
  - **雪莉反击 / 闪避**：双形态 **7/7 全项 PASS**，前景指枪手与持镜手粗黑线收细为暖梅紫彩线并向冷紫蓝桥接融入冰蓝白袖，格裙 `Z4 Ink: 11.4%→4.8% / 11.0%→4.9%`（`-55% ~ -58%`），`PaperGrain` 降至 `0.0035 / 0.0033`，`FlatInterior` 升至 `50.1% / 52.9%`；
- **Skill `v11.2` 固化**：同步升级 `SKILL.md`、`references/style-dna-metrics.md` 与 `scripts/audit-cutin-style.ps1`（新增 `ColInk%` / `PitchBlk%` / `LowerInk%` / `LowerGrad` / `PaperGrain` / `WaistCliff` 自动化门禁）。

### 5.4 Stage 24–25 三合一高阶画风诊断 ＆ 全套四图斜向光影/额影塑形（`v12.0`，28/28 全绿）
- **突破指标盲区（Stage 24）**：建立四行「三合一高阶画风诊断板」（眯眼降频 Notan 与光影方向角 `DirAngle`、虚实边线热力图 `Focus/Sec`、等眼距纯脸部 `ForeheadDrop`、140px 0.3 秒缩略条），首次揭示原作 `Ema_003 (115.0°)` 与 `Hiro_003 (64.1°)` 的严格 `90°±25.5°` 镜像斜光，以及汉娜平亮额头（`11.7` vs `35.6`）与碎片化装饰噪点；
- **全套四图高阶塑形收口（Stage 25）**：封装 [`.agents/skills/manosaba-cutin-style/scripts/sculpt-diagonal-lighting.ps1`](../../../.agents/skills/manosaba-cutin-style/scripts/sculpt-diagonal-lighting.ps1)（含深暗底保护防死黑、皮肤加权冷灰紫额影保护顶部金发、鬓花去噪、希罗/艾玛式受光缘微反光）与 [`.agents/skills/manosaba-cutin-style/scripts/audit-style-perception.ps1`](../../../.agents/skills/manosaba-cutin-style/scripts/audit-style-perception.ps1)，全套 4 张立绘全部通过 **7/7 自动化风格门禁（`28/28` 全绿、`AlphaDiff = 0 px`）**：
  - **汉娜反击 / 闪避**：`HeadBright: 84.0% / 89.1%`、`HardEdge: 15.3% / 14.4%`、`WaistCliff: 0.17 / 0.18`、`Dir: 78.2° / 72.4°`、`Focus/Sec: 3.25× / 3.03×`、反击额影 `ForeDrop = 33.4`；
  - **雪莉反击 / 闪避**：左翼斗篷彻底化作丝绒深蓝宝石、`FlatInterior: 52.6% / 55.5%`、`Shapes: 23 / 20`、`Top3Rest: 66.1% / 76.6%`、闪避斜光 `Dir = 106.3°`（与汉娜闪避 `72.4°` 严格镜像）、`Focus/Sec: 3.82× / 3.31×`、额影 `32.9 / 32.3`。

---

## 6. 下一阶段待办（合流与模组代码接入）

1. **合流与贴图入库**：待主分支 `ManosabaRefuteCutInMod` v1.0.0 合入 `main` 后，执行 `git rebase main`，将已定稿的 `backgrounds/{sherry,hanna}/`（16 张）与 `portraits/{sherry,hanna}/`（4 套前景 × 3 层 = 12 张）同步入库至 `mods/ManosabaRefuteCutInMod/data/`；
2. **多角色配置表驱动重构**：将 `CutInDecisionEngine` / `CutInOverlayRenderer` / `CutInTimelineEvaluator` 重构为多角色配置表查表驱动（接入 `HeroId = 305` 远野汉娜与 `HeroId = 306` 橘雪莉及各自着色常量与缩放锚点），补充 `305/306` 纯逻辑回归测试并跑通 `preflight.ps1 -ModId ManosabaRefuteCutInMod -CheckLogs`。

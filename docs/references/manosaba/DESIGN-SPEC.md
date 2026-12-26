# 橘雪莉（Sherry）＆ 远野汉娜（Hanna）定制论破动画设计规格书

本规格书记录 `ManosabaRefuteCutInMod` 扩展支持《魔法少女的魔女审判》联动角色 **橘雪莉（`HeroId = 306`）** 与 **远野汉娜（`HeroId = 305`）** 的美术调研结论、已定稿同构背景参数以及待实现双动作前景规划。

---

## 1. 联动角色真源与核心人设

| 角色 | 囚犯编号 | 吉星 `HeroId` | 面板 (HP/ATK/DEF) | 魔法 | 吉星派对技能 | 核心气质关键词 |
| :--- | :---: | :---: | :---: | :---: | :--- | :--- |
| **远野汉娜**（Tono Hanna） | 668 | **305** | 9 / 1 / 2 | 【飘浮 / 浮游】 | 飘浮魔法 / 幻想千金 / 挚友祝福 | 娇小高傲的大小姐仪态、贫寒家务缝纫反差、白羽与玫瑰幻想感 |
| **橘雪莉**（Tachibana Sherry） | 667 | **306** | 10 / 2 / 1 | 【怪力】 | 怪力投掷 / 侦探出击 / 挚友守护 | 自称名侦探的明朗自信、天不怕地不怕、微笑下暗藏怪力破坏力 |
| 二阶堂希罗（Nikaido Hiro） | 659 | 307 | — | 【死亡回溯】 | — | 原版原生论破（双动作同轮廓） |
| 樱羽艾玛（Sakuraba Ema） | 658 | 308 | — | 【杀死魔女】 | — | 原版原生论破（单动作双表情） |

---

## 2. 防跑偏视觉锚点清单（前景立绘生图必检项）

### 2.1 橘雪莉（Tachibana Sherry）
- **参考归档**：`sherry/sherry_01_normal.png`、`sherry/sherry_05_angry.png`、`sherry/sherry_sheet_expressions.png`、`sherry/sherry_sheet_ArmL.png`、`sherry/sherry_sheet_ArmR.png`、`sherry/pin_sherry.png`
- **色卡基准**：天蓝/晴空蓝发（`#6491B8`–`#8EC8FF`）、**琥珀金橙瞳**（`#FF9E1B`–`#FFD84D`）、炭黑斗篷（`#31384B`）、蓝白苏格兰格、官方钴蓝徽章 `#5A80C0`
- **必检特征**：
  1. 齐颈天蓝短发 + 两侧细长小麻花辫环 + 右刘海双细发夹；
  2. 黑蓝苏格兰格侦探贝雷帽，帽顶蹲着**系浅蓝蝴蝶结的白色鸽子玩偶** + 条纹圆章与细金珠链；
  3. 黑色侦探小斗篷 + 白翻领 + **一对白色迷你天使翼胸针**；灰马甲 + 浅蓝水手领带 + 白翼徽斜挎邮差包；
  4. 蓝白格纹百褶短裙 + 不对称袜（右黑过膝 / 左白荷叶短袜）；
  5. **银框放大镜**（黑蝴蝶结 + 古铜圆宝石）。

### 2.2 远野汉娜（Tono Hanna）
- **参考归档**：`hanna/hanna_01_normal.png`、`hanna/hanna_03_angry1.png`、`hanna/hanna_04_angry2.png`、`hanna/hanna_sheet_expressions.png`、`hanna/hanna_sheet_arms.png`、`hanna/pin_hanna.png`
- **色卡基准**：香槟浅草莓金发（`#DCB47D`–`#FFEBD8`）、**嫩翠绿/黄绿瞳**（`#84B829`–`#C6E854`）、**橄榄苔绿**礼服（`#71874C`）× 纯黑 × 纯白、金黄与纯白玫瑰、官方徽章 `#788F3C`
- **必检特征**：
  1. 极长、如无重力丝带向两侧飘起的**香槟金双马尾**；
  2. 橄榄绿钩针蕾丝维多利亚大软帽，缀黑荷叶边、**黄/白/黑三色玫瑰**、垂挂绿藤蔓、**左侧白色小羽翼与右侧白百合**；
  3. 橄榄绿扇贝边蕾丝披肩领 + 胸前蝴蝶结领饰与金色细饰（注意：小羽翼位于软帽左侧，**腰后无大翅膀**）；
  4. 多层次蓬裙（右胯大白玫瑰、左胯金黄玫瑰、**整圈立体白玫瑰裙摆**）+ 不对称玛丽珍鞋（右黑 / 左橄榄绿，中近景裁切至裙摆底边）；
  5. **非折叠双层纯白尖瓣花瓣羽扇**（正面底部横向缠绕青绿细叶藤，**无折扇褶骨、非折扇**，见 `hanna/hanna_03_angry1.png`）。

---

## 3. 原版背景像素特征值与已定稿同构背景

### 3.1 原版背景结构不变量（艾玛 / 希罗实测）
- **像素级同轮廓**：`ema_glass_001` 与 `hiro_glass_001` 的 Alpha `maxDiff = 0`（`623,730` 不透明像素完全一致），`001 → 003` 边缘崩缺同为精确 `6,076` 像素；
- **纯白单色光效蒙版**：`glass_lum`（`640×276`）与 `glass_kira`（`960×416`）均为纯白 `RGB(255,255,255)` + Alpha，颜色完全由渲染器 Tint 驱动；
- **暗角解析式**：`bg.png`（`256×144`）Alpha 场比特一致（中心 `173` → 边缘 `255`），颜色严格服从 `(6,5,10) → EdgeRGB` 线性插值；
- **7 段语义色域与空窗**：`ema_glass_001` 在 `H ∈ [50°, 180°]` 为 0 像素空窗，所有有色像素沿 `180° → 360° → 45°` 精准分离剑脊棱线、暗部、主拼花、过渡与冷翼、核心玫瑰、点睛撞色瓣、暖金属铅条 7 层结构。

### 3.2 定稿背景预览（OKLab 向量插值，零杂边、零切帧抖动）

详细参数与 16 张即插即用运行态贴图见 [backgrounds/README.md](backgrounds/README.md)。

![四角色彩绘玻璃 001 横向对比](backgrounds/previews/compare_4chars_glass_001.jpg)

![四角色碎裂峰值实机场景对比](backgrounds/previews/compare_4chars_in_scene.jpg)

![橘雪莉 2.20s 紧凑时间轴 6 关键帧模拟](backgrounds/previews/sherry_bg_storyboard.jpg)

![远野汉娜 2.20s 紧凑时间轴 6 关键帧模拟](backgrounds/previews/hanna_bg_storyboard.jpg)

---

## 4. 前景立绘画风特征差、已锁定双姿态与接入规划

### 4.1 日常立绘 vs 论破立绘定量画风差（$\Delta_{\text{Daily}\to\text{CutIn}}$）

![艾玛与希罗日常立绘 vs 论破立绘画风特征差实测](poses/previews/daily_vs_cutin_delta.jpg)

| 特征维度 | 日常立绘（Daily） | 论破立绘（Cut-In） | 雪莉 / 汉娜精绘目标 |
| :--- | :---: | :---: | :--- |
| 平均饱和度 (`MeanS`) | `0.22 / 0.38` | `0.49 / 0.70` (`+84%~+123%`) | 高饱和戏剧聚光，告别日常冷灰水彩 |
| 深暗区占比 (`Y<0.12`) | `15.8% / 36.4%` | `44.9% / 64.4%` (`+28%`) | 大面积压沉服饰暗褶，高亮聚焦面部与发光双眸 |
| 暗部色偏 (`DarkTint`) | 冷灰蓝 `RGB(20,25,34)` | 紫墨 / 深绯紫 | 雪莉染**深钴蓝墨影+琥珀边光**；汉娜染**深森墨绿墨影+香槟白金边光** |
| 线稿频度 (`EdgeEnergy`) | 偏高（细碎褶皱多） | 下降 `-22%~-25%` | 块面化利落剪影 + 轻水彩纸纹 + 眼部微光 |

### 4.2 已定稿的 4 套前景控制骨架（V4 / V4.1，详见 [MILESTONE.md](MILESTONE.md)）

四角色统一收紧为与艾玛/希罗一致的 `~3.8` 头身中近景（头部占比约 `27%`），并保持**左右重心镜像对称（艾玛 ↗ ↔ 希罗 ↖ ｜ 雪莉 ↗ ↔ 汉娜 ↖）**与双态同剪影联动：

![四套定稿前景骨架叠加真实彩绘玻璃总览](poses/previews/locked_4poses_on_glass.jpg)

![普通闪避四角色同屏对照](poses/previews/all4_lr_symmetry_dodge.jpg)

![闪避反击四角色同屏对照](poses/previews/all4_lr_symmetry_counter.jpg)

- **橘雪莉（`HeroId = 306`，↗ 对应艾玛膝上中近景）**：
  - 普通闪避：**`V4`**（[poses/sherry_dodge_v4.jpg](poses/sherry_dodge_v4.jpg) — 斜右上轻盈浮空 + 俏皮轻笑 + 左手按白鸽帽檐 + 右手胸腰侧紧凑持丝带放大镜 + 自然微曲浮空双腿，右黑过膝袜/左光腿）；
  - 闪避反击：**`V4`**（[poses/sherry_counter_v4.jpg](poses/sherry_counter_v4.jpg) — 同体态与中近景裁切，`1:1` 完整版：保留原 V4 狂气笑脸与大透视指枪「Bang!」，已完成**左手分层肩披风零穿模拎边修复**与**左翼斗篷完整收尖**）。
  - *精绘备忘*：`sherry_dodge_v4.jpg`（3:4）最左侧斗篷尖端略触左画框边，Route A 彩图精绘时扩为 `1:1` 留白收尖；`sherry_counter_v4.jpg` 已在 `1:1` 画幅内完整收尖。
- **远野汉娜（`HeroId = 305`，↖ 对应希罗裙摆中近景）**：
  - 普通闪避：**`V4`**（[poses/hanna_dodge_v4.jpg](poses/hanna_dodge_v4.jpg) — 斜左上微仰视高冷俯瞰 + 右手优雅斜托左肘 + 左手举非折叠纯白双层尖瓣羽扇（带横向叶藤）半遮面，裙摆自然收底无腿线）；
  - 闪避反击：**`V4.1`**（[poses/hanna_counter_v4_1.jpg](poses/hanna_counter_v4_1.jpg) — 同剪影傲气斥责 + 右手优雅略微叉腰 + 左手将纯白尖瓣羽扇沿视口 Z 轴约 `18°` 纵深夹角朝镜头 3D 前刺）。

### 4.3 约定生图工艺与 `ManosabaRefuteCutInMod` 接入清单
- **生图路线（已定，暂缓执行）**：放弃 3 样本自训 LoRA，采用**三阶段解耦路线 A**（锁定骨架蓝图 → 原生多图条件精绘与定点 Edit 精修穿搭 → 抠图去边 + 程序化 $\Delta_{\text{Daily}\to\text{CutIn}}$ 特征校准 + 按姿态自动生成 `*_lum`/`*_shadow`；必要时本机 Illustrious-XL 低重绘 `0.25~0.35` 补日漫笔触）。
- **代码接入清单（待主分支 `ManosabaRefuteCutInMod` 合入后 `rebase main` 执行）**：
  1. 将 `backgrounds/sherry/*.png`、`backgrounds/hanna/*.png` 与定稿前景（含独立姿态 `*_lum.png` / `*_shadow.png`）拷贝至 `mods/ManosabaRefuteCutInMod/data/`；
  2. `CutInDecisionEngine.cs`：`CutInCharacter` 新增 `Hanna = 3`（`HeroId = 305`）、`Sherry = 4`（`HeroId = 306`）与立绘键名映射；
  3. `CutInOverlayRenderer.cs` & `CutInTimelineEvaluator.cs`：将原有 `bool isHiro` 重构为轻量 `CharacterVisualProfile` 查表结构（前缀、3 组 Tint 常量、立绘缩放偏移、按姿态加载独立 `*_lum`/`*_shadow`）；
  4. 补充 `scripts/tests/ManosabaRefuteCutInMod.ps1` 覆盖 `305/306` 角色映射与双动作键名回归，并执行 `preflight.ps1` 全链路验收。

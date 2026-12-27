# 发版与 Forge 投稿工作流（按需读取）

本工作流仅在**准备正式发版、生成发布包或向 Forge 公共工坊投稿**时按顺序执行，本地日常开发与调试期无需打扰。

---

## 一、发版前复盘上一版 Forge 审核意见

若本次为已有模组的迭代更新，**动手发版前先查看 Forge 控制台审核记录**（`https://forge.hiynet.com/console/submissions`）：

1. 核对上一版审核通过时附带的审核员建议（如 `SdkVersion` 基线、权限补充、计时器/边界优化等）是否已在本版闭环或明确排期；
2. 顺手核对线上作品当前的「一句话简介」与本地 `AssemblyInfo.cs`、`ModEntry.cs` 是否存在漂移（详见下方第四步）。

---

## 二、玩家文案分级先审后落

面向玩家说人话、简短自然，避免堆砌底层 RPC、类名或内部实现术语：

| 发布类型 | 必须先交作者审改的内容 | 落盘时机 |
| --- | --- | --- |
| **纯 Bugfix 小版**（无新功能、无配置变动） | 2~4 行 Forge 版本更新说明 | 确认后再打包 / 投稿 |
| **功能更新版**（新增功能或改动配置） | Forge 版本更新说明 + 变动配置项展示名清单（`ConfigDoc.Of` → `config.json`）+ 将 `README.md` 草稿写入文件 | 确认后再 `apcsm sync` / 打包 / 投稿 |
| **新 Mod 首发** | 模组名与一句话简介（落盘 `AssemblyInfo.cs`、`ModEntry.Description` 与 Forge 简介）+ 全部配置展示名清单 + Forge 首发说明 + 将 `README.md` 草稿写入文件 | 确认后再同步落盘与投稿 |

---

## 三、同步配置与一键发版体检

1. **版本四处一致**：确认 `mods/<ModId>/AssemblyInfo.cs`、`<ModId>.csproj`（`<Version>`）、`ModEntry.Version`、`<ModId>.json` 完全一致。
2. **刷新默认值注意**：`apcsm sync` 默认保留既有 `config.json` 的值；若本版**修改了已有配置项的默认值或移除了旧配置键**，请加 `-ResetConfig` 一键重建干净默认配置：
   ```powershell
   .\scripts\preflight.ps1 -ModId <ModId> [-ResetConfig] [-CoverPath <封面图>] [-CheckLogs]
   ```
3. **体检必看核对项**：
   - `SdkVersion` 提醒：若声明的 `SdkVersion` 低于本机编译用的 `refs/sdk` 版本，确认未调用低版本不存在的 SDK 重载；
   - `SetDefault` 与 `config.json` 键集合一致（无漏键、无冗余旧键）；
   - 权限掩码相对上一版若有变动，确认已在更新说明或审核备注中透明披露；
   - ZIP 包审查通过（含标准 `/` 路径分隔符与 Unix `0644` 权限，无反斜杠、无 `.pdb`、无本机路径残留、无禁入文件、图片 `≤ 512×512` 且 `≤ 256 KB`）；
   - `apcsm check` 0 警告、`apcsm verify` 兼容、对应 `scripts/tests/<ModId>.ps1` 纯逻辑回归全绿。

---

## 四、Forge 网页投稿操作规范

1. **登录复用**：访问 `https://forge.hiynet.com/submit` 或作者控制台时，若显示未登录，先尝试点击右上角「登录」→「GitHub」以复用浏览器既有 GitHub 登录态；若仍需输入账号密码、二次验证或人机校验，则暂停交由作者手动完成（**严禁在仓库中保存任何登录态、Cookie 或 Token**）。
2. **更新已有作品保护既有线上文案**：
   - 已上架作品控制台入口为 `https://forge.hiynet.com/console/works`（「编辑资料」用于更换 1:1 封面与更新详细说明/README，「发布新版本」走 `/submit?modId=<ModId>`）；仍在审核中的投稿则可在投稿详情页用「编辑投稿资料」原位替换，已通过上架的版本必须升版本号走「发布新版本」；
   - 在作者控制台发布新版本或同步 README 时，**默认保留线上已有的「一句话简介」与标签，严禁静默覆盖**；若已在「编辑资料」更新好封面与 README，发布新版本表单中**不要勾选「同时更新模组基础展示资料」**；
   - 若发现线上「一句话简介」与本地 `AssemblyInfo.cs` 不一致，先向作者确认以哪版为准，并在确认后双向对齐。
3. **核对投稿字段**：上传标准 `dist/<ModId>-<ver>.zip`（与可选 1:1 封面图），核对自动解析的 `ModId`、版本号、`SdkVersion`、权限展示、Forge 托管开关及更新日志，提交后记录投稿追踪链接与 GUID。

---

## 五、Git 提交分拆与推送排障

- **多模组并行开发分拆提交**：不要在存在其他未完成模组的脏工作区直接 `git add .`，按模组或基建职责独立暂存并提交；纯逻辑测试已按模组拆分至 `scripts/tests/<ModId>.ps1`，天然隔离无冲突。
- **钩子门禁**：严禁使用 `--no-verify` 绕过 `pre-commit` / `pre-push`；推送基建脚本变更时，`pre-push` 仅构建校验提交树中已入库的模组，不会受本地未跟踪草稿模组干扰。
- **本机代理排障**：Windows 环境下若仅开启系统代理（未开 TUN 模式），Git（libcurl）不会自动继承系统代理，连接 GitHub 超时时可在本地终端按本机代理端口配置 Git 代理（例如 `git config --global http.https://github.com.proxy http://127.0.0.1:<port>`），切勿将本机端口或代理地址硬编码写入仓库脚本。

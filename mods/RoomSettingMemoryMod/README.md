# RoomSettingMemoryMod（记到起房间配置）

记住你每个模式上次开局的难度、地图和房间规则，重启游戏也不用每次重选；不同模式分开记录互不打架，想自动填回哪些项全由你勾选。

## 工作时机

- **开局记录**：订阅 `StartGameS2CRPC`（自定义房间开局）、`StartMatchS2CRPC` / `MatchSuccessS2CRPC`（匹配开局），将当前模式的真实配置按模式 ID 保存到 `state.json`。
- **进入同模式载入**：订阅 `UIManager.signal.showPanel`（进入房间列表 / 匹配入口）、`QueryRoomS2CRPC`（切换房间列表模式标签）与 `CreateMatchTeamS2CRPC`（进入匹配队伍），把该模式上次开局记录注入游戏原生 `RoomDefaultSetting`。

## 可配置项（`config.json`，支持热重载）

- **通用**：`enabled`（总开关）、`recordOnlyAsHost`（自定义房间仅当房主时记录，默认 `false`）
- **自定义房间**（默认仅开启难度）：
  - `rememberRoomDifficulty`（默认 `true`）
  - `rememberRoomMap`、`rememberRoomThinkTime`、`rememberRoomGameSpeed`、`rememberRoomUpgrade`、`rememberRoomLabel`、`rememberRoomPassword`（均默认 `false`；关闭密码记忆时自动清理已存密码）
- **匹配大厅**（默认仅开启 PVE 难度）：
  - `rememberMatchDifficulty`（默认 `true`）
  - `rememberMatchMap`、`rememberMatchGameMode`（默认 `false`）

# ReconnectReturnTeamMod（不要把我一个人留在这绝望的地方口牙）

闪退重连打完这局后，别把我一个人丢在大厅！自动帮你把断掉的队伍或房间状态接回来，无缝回到原组队房间。

## 工作方式（纯事件驱动、零轮询、零定时器）

- **精准识别启动重连局**：仅在启动后直接重连进入正在进行的对局时激活（监听 `ConnectS2C` / `OnlineSyncRoomIdS2C` / `SyncRoomS2C`，并兼容模组初始化时已在重连局中的情形），不影响正常开局与退房。
- **结算瞬间提前补齐（匹配组队）**：收到 `GameFinishS2C` 时（仍在结算界面、未离开战斗场景），若检测到重连导致 `MatchData.InTeam` 为假但持有原队号，立即在后台静默补拉一次 `RefreshMatchTeamInfoC2S`，等玩家点确认回大厅时直接走游戏原生逻辑回到组队界面；若服务端已移出则回到大厅瞬间凭队号兜底重进一次。
- **回大厅事件兜底（自定义房间）**：结算回大厅时若 `SyncRoomS2C` 失败、停留在 `Finish` 态或未能打开房间等待页，由对应 RPC / 面板事件触发至多一次回房尝试；房间已解散、满员或玩家主动退房时绝不重复拉回。

## 配置项（`config.json`，支持热重载）

- `enabled`：启用模组（默认 `true`）
- `returnMatchTeam`：【匹配】重连打完后自动回队（默认 `true`）
- `rejoinMatchTeamIfRemoved`：【匹配】已被移出时尝试凭队号重进（默认 `true`）
- `returnCustomRoom`：【自定义】重连打完后自动回房（默认 `true`）

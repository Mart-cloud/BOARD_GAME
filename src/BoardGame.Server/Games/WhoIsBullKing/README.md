# 谁是牛头王服务端适配器

此目录负责将 `BoardGame.Games.WhoIsBullKing` 规则接入好友牌局平台。它拥有房间状态机、WebSocket 协议、服务器计时和断线恢复，但复用平台提供的身份、房间码和共享实时策略。

## 文件

- `WhoIsBullKingModule.cs`：依赖注入注册、页面路由和 WebSocket 端点。
- `WhoIsBullKingService.cs`：房间、玩家、对局、计时器、消息处理和客户端快照。
- `README.md`：本模块维护说明。

浏览器客户端位于：

```text
src/BoardGame.Server/wwwroot/games/who-is-bull-king/index.html
```

纯规则位于：

```text
src/BoardGame.Games.WhoIsBullKing/WhoIsBullKingGame.cs
```

## 路由

| 路由 | 用途 |
|---|---|
| `/who-is-bull-king` | 游戏创建页和牌桌页面 |
| `/games/who-is-bull-king/ws?token=<guest-token>` | 实时 WebSocket 连接 |

WebSocket 连接必须使用平台 `IdentityService` 签发的游客令牌。昵称和头像来自统一大厅，游戏页不维护第二套身份。

## 房间流程

```text
创建房间
  -> 等待玩家
  -> 全员准备
  -> 房主开始
  -> 同时选牌
  -> 按牌号结算
  -> 等待客户端结算完成
  -> 下一轮
  -> 最终排名
  -> 返回等待页或全员确认重赛
```

创建房间使用 `RoomCodeRegistry.Allocate(GameTypeIds.WhoIsBullKing)`，房间销毁时必须释放。加入房间统一从平台大厅发起，游戏页面只提供创建房间。

## 关键状态

`BullRoom` 保存：

- 房间码、房主、玩家和房间设置。
- `lobby`、`playing`、`finished` 等房间状态。
- `choosing`、`resolving`、`row_choice`、`round_end`、`finished` 等阶段。
- 牌堆、队列、待出牌、公开牌、结算队列和回合历史事件。
- 回合截止时间、选行截止时间及对应服务端计时器。
- 结束投票、重赛请求和结算动画确认屏障。

服务端消息统一附带 `serverTimeUtc`。客户端只能用服务端截止时间和校准后的单调时钟显示倒计时。

## 结算与计时

每轮所有玩家完成选牌后，服务端按牌号升序发送 `resolution_update`。客户端逐张播放放置或吃牌动画，并在每张被吃牌完成时更新一次牛头分显示；动画结束后以服务端快照校准。

回合结算完成后，服务端进入 `round_end`，不启动下一轮倒计时。开始结算时在线的参赛玩家播放完本地队列后发送：

```json
{ "type": "resolution_complete", "round": 3 }
```

所有待确认的在线玩家完成后，服务端调用 `BeginTurnAsync`，生成下一轮新的完整截止时间。断线玩家会从等待集合移除；页面在结算期间刷新时，服务端通过 `resolution_confirmation_required` 让新连接完成当前轮确认；异常客户端另有 120 秒兜底。

## 连接与断线

- 同一玩家的新 WebSocket 会替代旧连接，旧连接关闭不能注销新连接。
- 断线后玩家标记为“未连接”，不会被视为主动退出。
- 对局中的玩家保留座位和手牌，重连后恢复同一房间与私有快照。
- 断线超过宽限期时，服务端可为该玩家自动出牌或自动选行，避免无限制计时设置卡死牌局。
- 等待页或结束页中的长期断线玩家会在宽限期后移除。
- 对局进行中拒绝 `exit_room`，玩家只能通过结束投票提前结束。

共享心跳、重连和投票时长定义在 `BoardGame.Common/RealtimePolicy.cs`。

## 结束投票与重赛

结束投票持续 30 秒，发起者自动同意。只有当前在线、非观战的参赛玩家需要同意；任何在线玩家拒绝或投票超时都会继续本局。空在线集合不会被误判为全员通过。

正常结束后，房主可以发起 60 秒重赛确认。参与确认的在线玩家全部同意后返回等待页重新准备；拒绝、超时或连接变化会取消该请求。

## 客户端命令

主要客户端命令包括：

- `create_room`
- `join_room`
- `get_room_settings`
- `update_room_settings`
- `set_ready`
- `start_game`
- `play_card`
- `retract_card`
- `choose_row`
- `player_interact`
- `request_end_game`
- `vote_end_game`
- `resolution_complete`
- `request_rematch`
- `rematch_response`
- `return_lobby`
- `exit_room`
- `ping`

协议当前是游戏模块内部契约；修改字段或消息顺序时必须同步更新 Web 客户端和浏览器回归脚本。

## 当前限制

- 房间状态保存在服务进程内存中，服务重启后不能恢复谁是牛头王的进行中房间。
- `WhoIsBullKingService` 当前集中管理房间和协议；扩展时应优先提取明确的持久化或协议边界，避免把平台服务复制进本模块。
- 原始 `temp_game/Take-6-` 只作为界面和历史实现参考，不参与正式构建或运行。

## 验证

从仓库根目录构建：

```powershell
dotnet build BoardGame.sln -c Release
```

双客户端浏览器回归需要先在一个终端启动 `5091` 端口的服务：

```powershell
.\scripts\run-server.ps1 -Port 5091
```

再在另一个终端运行：

```powershell
node scripts/visual-check-bull-king.mjs
```

该脚本覆盖统一身份、房间设置、在线状态、准备开局、撤回出牌、逐张计分、结算期间暂停倒计时、完整对局、提前结束和重赛。完整项目测试说明见根目录 `README.md`。

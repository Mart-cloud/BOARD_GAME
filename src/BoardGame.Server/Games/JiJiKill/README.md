# 吉吉杀服务端适配器

此目录把 `BoardGame.Games.JiJiKill` 规则内核接入好友牌局平台。它复用统一游客身份和全局房间码，负责房间、WebSocket、连接恢复、操作超时、私有快照与结束投票。

## 路由

| 路由 | 用途 |
|---|---|
| `/jiji-kill` | 吉吉杀创建页与牌桌 |
| `/games/jiji-kill/ws?token=<guest-token>` | 吉吉杀 WebSocket |

WebSocket 令牌由平台 `/api/guest` 签发。昵称与头像在统一大厅设置，吉吉杀页面不维护第二套身份。

## 房间流程

```text
创建或加入房间
  -> 4–8 人全员准备
  -> 房主开始并分配身份
  -> 每人从私有候选中选择角色
  -> 校长开始首回合
  -> 服务端推进出牌、响应与救援链
  -> 阵营胜利或全员结束投票
  -> 全员重新准备后可开启新局
```

房间创建使用 `RoomCodeRegistry.Allocate(GameTypeIds.JiJiKill)`。大厅输入房间码时，`/api/rooms/{roomCode}` 会返回 `/jiji-kill`，浏览器据此进入对应牌桌。

## 客户端指令

- 房间：`create_room`、`join_room`、`set_ready`、`start_game`、`exit_room`
- 开局：`select_character`
- 对局：`play_card`、`respond`、`end_action`、`discard_cards`
- 机制：`activate_skill`、`study_overnight`、`store_school_bus`
- 协作：`request_end_game`、`vote_end_game`、`ping`

对局指令可携带 `expectedVersion`。版本落后时服务端返回 `state_outdated` 并立即补发最新快照，避免刷新、重连或重复点击导致旧操作覆盖新状态。

## 私有状态

服务端为每位玩家单独生成 `state`：

- 仅本人收到自己的完整手牌、身份与角色候选。
- 其他角色只公开手牌数量；校长身份始终公开，其他身份在被劝退或牌局结束时公开。
- 当前响应者才能收到响应候选牌 ID。
- 装备、待办事项、角色、绩点、公开牌池和最近日志对全桌公开。

不能把 `JiJiKillGame` 直接序列化发送给浏览器，否则会泄露其他玩家手牌和隐藏身份。

## 计时与连接

- 角色选择 60 秒、正常回合 90 秒、响应 30 秒。
- 超时后服务端自动选角色、放弃响应、完成必要弃牌或结束出牌阶段，离线玩家不会卡住牌局。
- 同一玩家的新连接替代旧连接；30 秒连接宽限期内可恢复同一座位和私有状态。
- 对局中不能主动退出，只能发起 30 秒全员结束投票。

房间与进行中牌局当前保存在服务进程内存中，与谁是牛头王的现有实现一致；服务重启会关闭吉吉杀房间并释放其房间码。

## 验证

`BoardGame.IntegrationTests` 使用四个真实 WebSocket 客户端覆盖：创建与加入、全局房间码路由、准备开局、私有身份/手牌裁剪、角色选择、回合推进与全员结束投票。

# WebSocket 协议 v1

## 共享实时约定

UNO 与谁是牛头王都使用同一套实时约定：服务端每条消息都带 `serverTimeUtc`，客户端用它校准单调递增时钟后计算所有截止时间，不直接依赖本机 `Date.now()`。客户端每 15 秒发送 `ping`，服务端回应 `pong`；超过 45 秒没有收到消息则关闭连接并按 1、2、4、8、10 秒退避重连。浏览器重新联网或回到前台时立即尝试恢复。

断线只代表连接暂时不可用，不等同于主动退出。服务端保留对局中的玩家并继续执行回合超时自动操作；同一游客令牌重新连接时恢复原玩家、房间和私有状态。服务端比较连接实例，旧连接的关闭事件不能覆盖新连接。明确收到 `1008`（连接被新页面替换）时，客户端停止自动重连并提示从大厅重新进入。

UNO 连接地址：`ws://<server>:5080/games/uno/ws?token=<guest-token>`。旧地址 `/ws` 暂时保留用于兼容已有客户端。

客户端消息格式：

```json
{
  "type": "game.play",
  "requestId": "唯一请求 ID",
  "payload": {
    "cardId": "card-001",
    "chosenColor": "red",
    "declareUno": true,
    "expectedVersion": 12
  }
}
```

## 客户端命令

| type | payload |
|---|---|
| `room.create` | `{ "maxPlayers": 2..10 }` |
| `room.join` | `{ "code": "ABC123" }` |
| `room.changeSeat` | `{ "seatIndex": 0..maxPlayers-1 }` |
| `room.ready` | `{ "ready": true }` |
| `room.start` | `{}` |
| `room.rematch` | `{}`（旧客户端兼容；新客户端在结算后使用 `room.ready` / `room.start`） |
| `room.leave` | `{}` |
| `game.play` | `{ cardId, chosenColor?, declareUno, expectedVersion }` |
| `game.draw` | `{ expectedVersion }` |
| `game.pass` | `{ expectedVersion }` |
| `game.challengeUno` | `{ targetPlayerId, expectedVersion }` |
| `game.requestEnd` | `{ expectedVersion }` |
| `game.voteEnd` | `{ approve, expectedVersion }` |
| `state.sync` | `{}` |
| `ping` | `{}` |

`game.pass` 只在普通摸牌后有效，用于放弃刚摸到的牌并结束回合。

## 服务端消息

- `connection.ready`：身份认证完成。
- `command.ack`：命令已处理。
- `command.error`：命令被拒绝，`payload` 包含 `code` 和 `message`。
- `room.snapshot`：该玩家可见的完整房间与对局状态。
- `room.closed`：房间因所有玩家连续 10 分钟无操作而关闭，`payload.reason` 为 `idle_timeout`。

游客身份接口 `POST /api/guest` 接受 `{ token?, name, avatarId }`。`avatarId` 只能取服务器头像目录中的固定标识；房间玩家和对局玩家快照均返回 `avatarId`。
- `pong`：心跳回应。

每名玩家收到的 `room.snapshot.payload.game.myHand` 只包含自己的手牌。版本冲突时客户端会收到 `version_conflict`，随后服务器下发最新快照。

关键快照字段：

- `players[].seatIndex`：房间中的绝对座位号。
- `game.pendingDrawCount`：当前累计罚牌数量。
- `game.mustPlayAfterPenalty`：累计罚牌已结算，当前玩家可直接出合法牌，或调用 `game.draw` 进入普通摸牌。
- `game.drawnCardId`：普通摸牌后唯一允许打出的牌；非空时客户端可调用 `game.play` 打出它，或调用 `game.pass` 结束回合。
- `game.unoChallengeTargetPlayerIds`：当前仍处于漏喊 UNO 质疑窗口的玩家 ID；任意非目标玩家都可在任何回合通过 `game.challengeUno` 质疑。有效质疑结算后只移除被质疑玩家的 ID，其他玩家的质疑窗口继续独立有效。
- `game.endVote`：活动中的提前结束投票，包含发起者、截止时间和已同意玩家；没有活动投票时为 `null`。只有 `game.players[].connected` 为 `true` 的玩家需要表决，掉线成员不阻塞投票通过。
- `game.endRequestCooldownUntilUtc`：当前查看者再次允许发起投票的时间；每位玩家独立计算。
- `game.endReason`：正常获胜为 `winner`，在线成员投票提前结束为 `vote`，监管管理员终止为 `admin`；非获胜结束时 `winnerId` 为 `null`。

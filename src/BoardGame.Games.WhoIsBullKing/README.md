# 谁是牛头王规则模块

`BoardGame.Games.WhoIsBullKing` 是谁是牛头王的纯规则项目，目标是保存不依赖浏览器、WebSocket、房间生命周期和文件存储的确定性规则。

## 当前职责

`WhoIsBullKingGame.cs` 提供：

- `BullCard`：牌号和牛头数的数据模型。
- `TotalCards`：固定的 104 张牌。
- `CardCatalog`：1-104 号完整牌目录。
- `BullsFor(number)`：计算单张牌的牛头数。
- `Score(cards)`：汇总一组牌的牛头分。
- `FindPlacementRow(rows, card)`：查找当前牌应接入的队列；没有合法队列时返回 `null`，由上层要求玩家选行。

牌面计分规则：

| 条件 | 牛头数 |
|---|---:|
| 55 号牌 | 7 |
| 11 的倍数 | 5 |
| 10 的倍数 | 3 |
| 5 的倍数 | 2 |
| 其他牌 | 1 |

放置规则会在所有“队尾牌号小于当前牌号”的队列中，选择队尾牌号最大的队列。

## 不属于本项目的内容

以下职责位于 `BoardGame.Server/Games/WhoIsBullKing`：

- 房间创建、加入、准备、房主和观战。
- 洗牌、发牌与进行中牌局状态。
- 回合倒计时、自动出牌和自动选行。
- WebSocket 消息、身份认证和按玩家裁剪的快照。
- 断线重连、结束投票、结算动画确认和重赛。
- 与全局房间码注册表的集成。

浏览器界面位于 `BoardGame.Server/wwwroot/games/who-is-bull-king/index.html`。

## 维护原则

- 保持命名空间 `BoardGame.Games.WhoIsBullKing`。
- 规则方法不读取系统时间、不访问网络、不写文件、不依赖 ASP.NET Core。
- 可复用且确定性的规则优先放在这里；会话状态和异步流程留在服务端适配器。
- 修改牛头计算或放置算法时应增加无网络单元测试。

## 构建

从仓库根目录运行：

```powershell
dotnet build src/BoardGame.Games.WhoIsBullKing/BoardGame.Games.WhoIsBullKing.csproj
```

整个解决方案的运行、测试和部署方式见仓库根目录 `README.md`。

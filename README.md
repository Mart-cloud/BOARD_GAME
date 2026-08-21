# 好友牌局

好友牌局是一个面向朋友聚会的在线桌游平台。目前正式提供 UNO、谁是牛头王（6 nimmt! / Take 6）和吉吉杀，玩家通过浏览器进入统一大厅，设置昵称和头像后创建或加入牌局。

项目只维护 Web 版本。Windows、Android 和 iOS 均通过现代浏览器访问，不再维护或发布原生客户端。

## 当前游戏

| 游戏 | 入口 | 人数 | 状态 |
|---|---|---:|---|
| UNO | `/uno` | 2-10 人 | 可玩 |
| 谁是牛头王 | `/who-is-bull-king` | 2-10 人 | 可玩 |
| 吉吉杀 | `/jiji-kill` | 4-8 人 | 可玩 |

首页 `/` 是统一游戏大厅。创建房间前先选择游戏；加入房间只需在大厅输入六位房间码，平台会识别房间所属游戏并跳转到对应牌桌。

## 平台能力

- 统一游客身份：昵称和头像在大厅设置，由各游戏共享并实时同步。
- 全局房间码：`RoomCodeRegistry` 为所有游戏分配同一命名空间内的房间码，不同游戏不会同时使用相同的有效房间码。
- 服务端权威：洗牌、发牌、行动验证、计时、计分和胜负均由 ASP.NET Core 服务端决定。
- 私有状态：WebSocket 快照按玩家裁剪，其他玩家无法读取你的手牌。
- 统一时间：服务端消息携带 `serverTimeUtc`，浏览器使用校准后的单调时钟显示倒计时，避免本机时钟不同步造成误判。
- 连接恢复：客户端具有心跳、失活检测和指数退避重连；旧连接不能覆盖新连接，临时断线不会被视为主动退出。
- 在线状态：房间内明确显示玩家“已连接”或“未连接”。
- 结束投票：请求持续 30 秒，仅当前在线玩家参与；在线玩家全部同意才会提前结束。
- 响应式界面：支持桌面和移动浏览器。

共享实时参数位于 `src/BoardGame.Common/RealtimePolicy.cs`，浏览器共用逻辑位于 `src/BoardGame.Server/wwwroot/platform/realtime.js`。

## UNO

UNO 使用 108 张经典牌组，规则引擎位于 `src/BoardGame.Games.Uno`。

当前实现包括：

- 数字牌、跳过、反转、`+2`、万能牌和万能 `+4`。
- 累计罚牌、摸牌堆耗尽后重洗弃牌堆，以及跨洗牌边界继续摸牌。
- 普通摸牌后可以打出手中任意合法牌，也可以过牌。
- 最后一张必须是数字牌。
- 喊 UNO、漏喊 UNO 质疑窗口和对应视听反馈。
- 45 秒服务端回合倒计时与超时自动操作。
- 候场准备、换座、房主开局、结束后重新准备。
- 顺时针和逆时针方向显示、当前回合呼吸提示。
- 互动道具、罚牌动画、音效和移动端手牌布局。
- 房间、进行中牌局和完成记录的 JSON 持久化。
- 管理监控与本地测试牌桌。

详细规则见 `docs/RULES.md`，UNO WebSocket 协议见 `docs/PROTOCOL.md`。

## 谁是牛头王

谁是牛头王使用 1-104 号牌。每轮所有玩家同时暗出一张牌，服务端按牌号从小到大依次放置；无法接入或队列溢出时，玩家吃掉对应牌并累计牛头分，最终分数最低者排名靠前。

当前实现包括：

- 可配置手牌数量、初始队列数、队列上限、回合时间、选行时间和观战权限。
- 准备、房主开局、观战和等待房间设置同步。
- 点击、双击、拖拽出牌，结算前可撤回。
- 服务端超时自动出牌和自动选行；断线玩家不会卡住对局。
- 逐张吃牌动画与逐张牛头分更新，结束后由服务端权威分数校准。
- 吃牌结算期间暂停回合计时；在线玩家完成本地结算后，服务端才开始下一轮完整倒计时。
- 对局中禁止主动退出，只能通过全员结束投票提前结束。
- 互动道具、音效、粒子、手牌排序、动画速度和主题设置。
- 完整规则书、回合历史、最终排名和上局详细分数。
- 60 秒全员确认的“再来一局”流程。

规则模块说明见 `src/BoardGame.Games.WhoIsBullKing/README.md`，服务器模块说明见 `src/BoardGame.Server/Games/WhoIsBullKing/README.md`。

## 吉吉杀

吉吉杀是以校园生活重新设计的身份卡牌游戏。4–8 名玩家分别扮演校长、班长、逃课生或卷王，从 18 名角色中选择一名，通过点名、签到、知识牌、装备和角色技能围绕“绩点”展开对抗。

当前 Web 版本包括：

- 108 张标准牌、五个装备区域、延时知识牌、校园事件和牌堆重洗。
- 校长公开、其他身份隐藏，按玩家裁剪身份、候选角色与手牌快照。
- 准备、判定、摸牌、出牌、弃牌六阶段以及服务端操作倒计时。
- 点名/签到、上课、群体检查、开卷考和挂科边缘救援的多人响应链。
- 18 名角色、主要主动与锁定技能、刷夜复习、作业本、学期时间轴和觉醒技。
- 长杆晾衣架、折叠椅、小抄、学生会工作证和阿强连招等可选择的连续响应。
- 断线重连、超时自动处理、全员结束投票及结束后重新准备开局。
- 桌面与移动浏览器牌桌、角色选择、目标/弃牌选择、规则速查和牌局记录。

首个 Web 版本以 `rule.md` 的 4–8 人身份局为正式玩法。单挑、合作“打老师”PVE，以及标为可选的室友羁绊和巡视老师没有混入默认状态机，后续可作为独立房间模式扩展。

完整设计文档见 `rule.md`；规则内核说明见 `src/BoardGame.Games.JiJiKill/README.md`，服务器协议说明见 `src/BoardGame.Server/Games/JiJiKill/README.md`。

`temp_game/Take-6-` 仅保存最初的 Node.js/`ws` 项目作为参考，正式运行不会启动其中的服务器，也不会使用其中的 `node_modules`。

## 技术栈

- .NET 8 / ASP.NET Core
- C# 游戏规则与房间服务
- 原生 HTML、CSS 和 JavaScript
- WebSocket 实时通信
- JSON 文件持久化
- Docker / Docker Compose
- Playwright 浏览器回归脚本

项目启用可空引用类型、隐式 using、警告即错误和固定区域性构建。

## 项目结构

```text
BoardGame.sln
src/
  BoardGame.Common/                       跨游戏实时策略
  BoardGame.Games.Uno/                    UNO 纯规则引擎
  BoardGame.Games.WhoIsBullKing/          谁是牛头王纯规则函数
  BoardGame.Games.JiJiKill/               吉吉杀纯规则引擎
  BoardGame.Server/                       ASP.NET Core Web 服务
    Games/Uno/                            UNO 房间、计时与协议
    Games/WhoIsBullKing/                  谁是牛头王房间、计时与协议
    Games/JiJiKill/                       吉吉杀房间、计时与协议
    wwwroot/platform/                     游戏大厅与共享浏览器代码
    wwwroot/games/uno/                    UNO Web 客户端
    wwwroot/games/who-is-bull-king/       谁是牛头王 Web 客户端
    wwwroot/games/jiji-kill/              吉吉杀 Web 客户端
tests/
  BoardGame.Tests/                        无网络规则测试
  BoardGame.IntegrationTests/             HTTP 与真实 WebSocket 集成检查
docs/                                     规则和协议说明
scripts/                                  运行、测试、资源与视觉回归脚本
temp_game/Take-6-/                        原始牛头王项目参考，不参与正式运行
```

每款正式游戏按“规则项目 + 服务端适配器 + Web 客户端”组织。平台身份、全局房间码和共享实时策略不应复制到单个游戏模块中。

## 本地运行

环境要求：

- .NET 8 SDK
- Windows PowerShell（使用仓库脚本时）

在项目根目录运行：

```powershell
.\scripts\run-server.ps1
```

默认监听 `0.0.0.0:5080`，本机打开：

```text
http://127.0.0.1:5080
```

指定其他端口：

```powershell
.\scripts\run-server.ps1 -Port 5090
```

也可以直接使用 .NET CLI：

```powershell
dotnet run --project src/BoardGame.Server/BoardGame.Server.csproj --urls http://0.0.0.0:5080
```

健康检查地址为 `/api/health`。

## 测试

构建解决方案并运行规则测试：

```powershell
.\scripts\test.ps1
```

当前规则测试基线为 48 项。

集成测试需要先启动服务：

```powershell
.\scripts\run-server.ps1
```

在另一个终端运行：

```powershell
.\scripts\test-integration.ps1
```

也可以指定服务器地址：

```powershell
.\scripts\test-integration.ps1 -ServerUrl http://127.0.0.1:5090
```

当前集成基线为 22 项，覆盖大厅、身份、全局房间码、UNO 双客户端通信、吉吉杀 Web 入口、四客户端身份与手牌隔离、回合推进、结束投票、重连和监控操作。

`scripts/visual-check-*.mjs` 使用 Playwright 检查桌面/移动布局和关键交互。其中 `visual-check-bull-king.mjs` 会运行两名真实浏览器玩家，覆盖身份同步、逐张计分、结算计时屏障、完整对局和重赛。

## 数据

从源码运行时，数据目录为 `src/BoardGame.Server/data`：

```text
data/
  guests.json             游客身份和访问令牌
  room-codes.json         全平台有效房间码登记
  rooms/*.json            UNO 等已接入持久化的房间快照
  matches/*.json          已完成对局记录
```

当前未使用 SQL 数据库。不要把真实 `guests.json`、访问令牌或管理密钥提交到版本库。备份时应备份整个数据目录。

谁是牛头王当前房间状态保存在服务进程内存中，服务重启后不会恢复该游戏的进行中房间；全局房间码登记仍由平台统一管理。

## Docker 部署

仓库提供 `Dockerfile` 和 `compose.yaml`。构建并启动：

```bash
docker compose up -d --build
docker compose ps
docker compose logs -f server
```

Compose 将主机 `5080` 映射到容器 `5080`，并将 `/app/data` 保存到 `board-game-data` 命名卷。停止容器不会自动删除数据卷。

生产环境建议在服务前使用支持 WebSocket 的 HTTPS 反向代理，并只开放必要端口。

## 管理监控

在 `.env` 中设置高强度随机密钥：

```dotenv
MONITOR_ACCESS_KEY=请替换为足够长的随机字符串
```

重新启动后可访问：

```text
/monitor/<MONITOR_ACCESS_KEY>
```

监控页面包含房间和游客信息，并可以终止 UNO 活跃对局。不要公开该地址，不要将真实密钥提交到 Git。

## 局域网访问

1. 服务器和玩家设备连接同一局域网。
2. Windows 管理员终端运行 `.\scripts\allow-firewall.ps1`。
3. 用 `ipconfig` 查询服务器 IPv4 地址。
4. 玩家访问 `http://<服务器 IPv4>:5080`。

公网部署应使用 HTTPS；否则浏览器的部分安全能力和网络环境可能限制体验。

## 新增游戏

新增正式游戏时应遵守以下边界：

1. 在 `src/BoardGame.Games.<Name>` 中放置不依赖 UI、网络和存储的规则逻辑。
2. 在 `src/BoardGame.Server/Games/<Name>` 中注册服务、HTTP 路由和 WebSocket 端点。
3. 在 `src/BoardGame.Server/wwwroot/games/<slug>` 中放置游戏 Web 客户端。
4. 使用平台 `IdentityService`，不要在游戏内部重复要求昵称或头像。
5. 使用 `RoomCodeRegistry.Allocate(gameType)` 申请房间码，退出或解散时释放。
6. 加入房间继续由统一大厅处理，不在游戏创建页增加加入入口。
7. 所有截止时间使用服务端 UTC 时间，并复用共享心跳与重连策略。
8. 断线不是退出；游戏必须定义断线代管、重连恢复和在线成员投票行为。
9. 为规则、HTTP/WebSocket 协议和桌面/移动关键流程增加相应测试。

## 维护范围

项目自 2026-08-08 起只维护 Web 版本。Unity 客户端、Windows 原生打包、Android/iOS 构建脚本和相关历史产物已经移除。Windows 本机运行 ASP.NET Core 服务和 Linux Docker 部署仍属于受支持的 Web 服务端运行方式。

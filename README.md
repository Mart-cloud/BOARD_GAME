# 好友牌局

面向朋友聚会的跨平台 UNO 联机应用。Windows 电脑运行权威服务端，Windows、Android 和 iOS 设备可以通过 Unity 原生客户端或响应式网页客户端加入游戏。

## 已实现

- 游客身份和昵称持久化
- 六位房间码、2-10 人房间、准备和房主开局
- 16 个像素动物头像，网页与 Unity 客户端统一显示
- 扇形手牌、悬浮光边、拖拽出牌和独立过牌按钮
- 108 张经典 UNO 牌组
- 数字牌、跳过、反转、+2、万能牌和万能 +4
- 服务端洗牌、发牌、操作验证和胜负判断
- 45 秒回合倒计时和超时自动摸牌
- 最后一张必须是数字牌；漏喊 UNO 改为由其他玩家在有效窗口内主动质疑
- 对局设置支持本机音量控制，以及带 20 秒独立冷却和全员表决的提前结束投票
- +2 可接任意颜色的 +2 或 +4，+4 只能继续接 +4；普通回合中 +4 与万能牌一样随时可出
- 摸完累计罚牌后可直接出合法牌或进行普通摸牌；普通摸牌后只能处理新摸到的牌
- 候场时可换座，自己固定显示在下方，真实上家和下家围绕牌桌排列
- 所有玩家连续 10 分钟无操作时自动关闭房间；心跳和服务器自动回合不刷新活动时间
- 个性化状态快照，其他玩家无法看到你的手牌
- 状态版本校验、重复连接替换和自动断线重连
- 房间、活跃对局和已结束对局的 JSON 持久化
- 可安装的 PWA 应用外壳
- Unity 6 原生客户端（Windows、Android、iOS 共用代码）
- 规则测试和双客户端真实 WebSocket 集成测试

## 待实现
1别人摸牌不能出，其他人右下角会显示
2增加扔鸡蛋扔番茄和鲜花的表情
3配曲和音效
4增加嘲讽的表情
5开局时看不清名字
6一局游戏结束之后，玩家在房间内准备时如果有玩家成员退出该房间，他无法再次回到该房间，这是一个bug，无论正常结束一个对局还是投票结束一个对局，只要对局结束，房间内还存在玩家，就应该先保留房间号，并且有空位时允许新玩家进入，但若一个房间内的所有玩家在20分钟内没有任何操作则无条件解散该房间。
7顺时针逆时针
8头像加卡皮巴拉
9喊uno特效


## 快速启动

在 PowerShell 中运行：

```powershell
.\scripts\run-server.ps1
```

本机浏览器访问：

```text
http://127.0.0.1:5080
```

首次进入时设置昵称。一名玩家创建房间并分享六位房间码，其他玩家输入房间码加入。所有玩家准备后由房主开始。

## 手机和其他电脑加入

1. 让所有设备连接同一个局域网。
2. 在服务器电脑上以管理员身份运行 `.\scripts\allow-firewall.ps1`。
3. 运行 `ipconfig`，找到服务器电脑的 IPv4 地址，例如 `192.168.1.20`。
4. 其他设备访问 `http://192.168.1.20:5080`。

Windows 和 Android 浏览器可以将页面安装或添加到主屏幕。iOS Safari 可以使用“分享 -> 添加到主屏幕”。局域网 HTTP 环境下，部分浏览器只会创建网页快捷方式；完整 PWA 安装和可靠的 iOS 后台恢复需要 HTTPS。朋友异地联机时建议使用 Tailscale，并通过 HTTPS 入口访问。

## 测试

规则和构建测试：

```powershell
.\scripts\test.ps1
```

服务端运行时执行真实双客户端联机测试：

```powershell
.\scripts\test-integration.ps1
```

## 发布 Windows 服务端

```powershell
.\scripts\publish-windows.ps1
```

输出位于 `deploy/output/server`。目标电脑需要安装 .NET 8 Runtime，运行：

```powershell
.\BoardGame.Server.exe
```

## Unity 原生客户端

Unity 项目位于 `client-unity`。首次使用前需要在 Unity Hub 登录并激活免费的 Unity Personal 许可证，然后运行：

```powershell
.\scripts\open-unity.ps1
```

客户端启动后填写服务端地址和昵称。Unity 本机客户端使用 `http://localhost:5080`，避免系统代理错误接管环回请求；手机真机使用服务器电脑的局域网地址，例如 `http://192.168.1.20:5080`。

命令行构建：

```powershell
.\scripts\build-unity.ps1 -Target Windows
.\scripts\build-unity.ps1 -Target Android
.\scripts\build-unity.ps1 -Target iOS
```

Windows 输出到 `deploy/output/unity-windows`，Android APK 输出到 `deploy/output/android`，iOS 输出到 `deploy/output/ios-xcode`。Windows 可以生成 iOS Xcode 工程，但最终编译、签名和真机安装必须在 macOS/Xcode 中完成。

Unity Hub、编辑器、模块、安装包、包缓存、日志和临时文件均位于 `H:\Board_game_download`。详细说明见 `docs/UNITY_CLIENT.md`。

## 数据目录

运行数据位于 `src/BoardGame.Server/data`：

- `guests.json`：游客身份
- `rooms/*.json`：等待中和进行中的房间
- `matches/*.json`：已结束对局

备份时复制整个 `data` 目录。不要公开分享 `guests.json`，其中包含游客访问令牌。

## 项目结构

```text
src/BoardGame.Domain/       UNO 规则引擎
src/BoardGame.Server/       ASP.NET Core 服务端和 PWA 客户端
client-unity/               Unity 6 原生客户端
tests/BoardGame.Tests/      无网络规则测试
tests/BoardGame.IntegrationTests/ 真实 HTTP/WebSocket 测试
docs/                       规则、协议和验收记录
scripts/                    运行、测试、发布和防火墙脚本
```

PWA 继续作为无需安装的轻量入口；Unity 客户端复用同一套 HTTP/WebSocket 协议和服务端规则，可生成 Windows 应用、Android APK 和 iOS Xcode 工程。

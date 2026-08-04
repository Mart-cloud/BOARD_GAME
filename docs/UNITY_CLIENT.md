# Unity 原生客户端

## 安装位置

为避免占用 C 盘，Unity 相关大文件统一放在：

```text
H:\Board_game_download\UnityHub       Unity Hub 3.19.5
H:\Board_game_download\CLI            Unity CLI 0.1.0-beta.3
H:\Board_game_download\Editors        Unity 6.3.21f1 LTS 和构建模块
H:\Board_game_download\downloads      已校验的安装包
H:\Board_game_download\UnityCache     Unity Package Manager 缓存
H:\Board_game_download\temp           安装和构建临时目录
H:\Board_game_download\logs           Unity 批处理日志
```

`%APPDATA%\UnityHub` 只保留少量登录配置和日志。`downloads`、Hub/GPU/WebGPU/GraphQL 缓存以及 `%LOCALAPPDATA%\Unity\Caches` 都是指向 H 盘的目录联接，不在 C 盘保存实际缓存内容。

## 已安装工具链

- Unity Editor `6000.3.21f1`
- Windows Standalone Support
- Android Build Support
- OpenJDK `17.0.18+8`
- Android SDK Platform/Build Tools `36.0.0`
- Android Platforms 34、35、36
- Android NDK `r27c`
- CMake `3.22.1`
- iOS Build Support

## 首次激活

Unity Editor 需要 Unity Personal 许可证。运行：

```powershell
.\scripts\open-unity-hub.ps1
```

在 Hub 中登录 Unity ID 并激活 Unity Personal。许可证属于个人账户，项目和安装文件无需移动。

完成后可直接打开项目：

```powershell
.\scripts\open-unity.ps1
```

## 联机方式

1. 运行 `scripts/run-server.ps1`。
2. 本机客户端填写 `http://localhost:5080`。Unity 在启用系统代理时可能错误代理 `127.0.0.1`，因此默认使用 `localhost`。
3. 手机与服务器连接同一局域网。
4. 以管理员身份运行 `scripts/allow-firewall.ps1`。
5. 手机客户端填写服务器电脑的 IPv4 地址，例如 `http://192.168.1.20:5080`。

客户端使用 `/api/guest` 创建或恢复身份，并通过 `/ws?token=...` 接收个性化房间快照。所有出牌合法性、摸牌、回合和胜负仍由服务端裁定。

## 构建

```powershell
.\scripts\build-unity.ps1 -Target Windows
.\scripts\build-unity.ps1 -Target Android
.\scripts\build-unity.ps1 -Target iOS
```

Android 构建会允许局域网 HTTP 访问并声明网络权限。iOS 导出会写入本地网络用途说明和 ATS 设置。Windows 无法完成 iOS 最终签名，需将 `deploy/output/ios-xcode` 放到 macOS 上使用 Xcode 构建。

已验证的输出：

```text
deploy\output\unity-windows\BoardGame.exe
deploy\output\android\BoardGame.apk
deploy\output\ios-xcode\Unity-iPhone.xcodeproj
```

Windows 客户端已完成 1280x720 窗口像素检查、创建房间、第二客户端加入、断线状态和房间恢复检查。Android APK 已验证 v2 签名、ARM64/ARMv7、API 25-36、INTERNET 权限和局域网明文访问配置；真机检查尚未执行。

# 第一阶段验收

- [x] Windows 本机可启动服务端
- [x] Windows、Android、iOS 可通过现代浏览器访问同一客户端
- [x] 游客身份和昵称
- [x] 创建、加入、离开房间
- [x] 2-10 人响应式环形座位、换座和准备锁定
- [x] 结算后玩家退出或重新准备，全员准备后由房主开始下一局
- [x] 完整 UNO 牌组及服务端规则
- [x] 个性化手牌快照
- [x] 回合倒计时和超时动作
- [x] 断线状态、自动重连和状态同步
- [x] 活跃房间和已结束对局落盘
- [x] 响应式牌桌和 PWA 清单
- [x] 17 项规则自动化测试
- [x] 8 项真实 HTTP/WebSocket 集成检查
- [x] 全员连续 10 分钟无操作时自动关闭房间
- [x] Unity 6 原生客户端源码和跨平台构建脚本
- [x] Android SDK、NDK、OpenJDK 与 iOS Build Support 安装
- [x] Unity Personal 许可证激活、编辑器导入和批处理编译检查
- [x] Windows 原生客户端构建、像素检查与双客户端联机检查
- [x] Android APK 构建、签名、ABI 和网络清单检查
- [x] iOS Xcode 工程导出和 Info.plist 网络配置检查
- [ ] Android 真机安装、横竖屏和局域网联机检查
- [ ] macOS/Xcode 下的 iPhone 真机专项测试
- [ ] 四台真实设备持续 50 局压力测试
- [ ] HTTPS 异地访问入口

Unity Personal 已激活，Windows、Android 和 iOS 三个目标均已由 Unity 批处理构建成功。Android 当前缺少已连接真机；Apple 最终构建仍需要真实 macOS/Xcode、签名身份和设备。代码库已保留自动构建、网络权限和恢复能力。

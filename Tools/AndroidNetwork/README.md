# SaltLine 内置房间组网（开发中）

目标：玩家继续使用原联机大厅查找、创建和加入房间，无需另装 Astral。
本集成使用官方 EasyTier JNI，并未复制 Astral 应用源码。

## 固定来源与重建

EasyTier v2.7.0，提交 `8b7f1f0196edb5b580829ed5f135050fb5853478`：
https://github.com/EasyTier/EasyTier/tree/8b7f1f0196edb5b580829ed5f135050fb5853478

Rust 1.95+、Android NDK r27c、protoc、Android SDK 35、Java 编译器。
原生库按 LGPL-3.0 动态链接；`easytier-16k.patch` 是本地原生构建修改。
保留源代码、许可证及重建说明，替换 AAR 中 `jni/<ABI>/libeasytier_android_jni.so` 可以重链接。

```
export ANDROID_NDK_HOME=/path/to/android-ndk-r27c
export PROTOC=/path/to/protoc
sh Tools/AndroidNetwork/build_native.sh /path/to/EasyTier
javac -source 8 -target 8 -encoding UTF-8 \
  -bootclasspath /path/to/android-35/android.jar \
  -d /tmp/saltline-classes $(find Tools/AndroidNetwork/src -name '*.java')
python3 Tools/AndroidNetwork/package_plugin.py \
  --classes /tmp/saltline-classes --easytier /path/to/EasyTier
```

生成 `Assets/Plugins/Android/SaltLineRoomNetwork.aar` 后仍需运行原 Unity 构建流程。
脚本要求 arm64-v8a 和 armeabi-v7a 两个 ABI，不能用缺库的 AAR 假装完成。

## 连接与生命周期

- 协议 8；大厅为每个房间生成独立网络名、密钥及每个成员唯一虚拟地址。
- 房主地址为 `10.203.77.1`；游戏只路由此房间的 `/24` 子网。
- 大厅、引导、STUN 都固定到 `156.254.6.107`，不使用默认公共 STUN。
- Android 系统首次会要求 VPN 授权；一台设备同时只能维持一个系统 VPN，可能替换已有代理。
- 先安装游戏网络路由，再创建 Unity 游戏传输套接字。
- 授权和准备中的房间暂不公开；游戏服务就绪后才发布。准备阶段保留 90 秒，避免授权时暂停 Unity 心跳导致过早过期。
- 离开房间停止组网；服务重建通过同一个串行工作线程释放自己的实例。
- Unity 传输真正完成连接，才算成功进入房间；TUN 启动不代表已连接房主。
- 穿透与延迟取决于两端网络，未保证所有网络可直连，服务器回退不会降低原本较高的服务器 RTT。

## 测试边界

Node 大厅及兼容测试、Java 源码编译、C# 语法检查分别执行。
`smoke_network.py` 使用四个真实核心进程验证协调节点发现、跨房间隔离、经协调节点的加密 UDP 收发，以及显式回环直连后的加密 UDP 收发。
当前环境只能绑定回环地址，因此通过显式回环连接测试直接隧道；此测试没有验证自动 NAT 穿透，也不能替代安卓 VPN 与异地真机联机测试。
本机没有 Unity 编辑器或安卓真机；未完成 Unity APK 编译、双机异地联机和功耗验收。

地图当前由 WorldFactory 同步生成，因此加载界面只报告准备/生成/首帧等阶段与耗时。
没有真实资源下载时，不显示伪造的 MB 已加载/总量。

# 实际测试矩阵 — v0.2 画质升级

| 检查 | 方法 | 实际结果 |
|---|---|---|
| 两张地图、69 原碰撞体 | 静态 JSON 检查 + 与 v0.1 字节对比 | 通过 |
| 13 原始 GLB、原动画数据 | GLB 块结构与 SHA/字节对比 | 通过；模型实际渲染未测 |
| 9 UltraBase 高分辨率纹理 | Pillow 逐像素对比原 UltraWebP | 通过，全部无损匹配 |
| 6 UltraRelief normal/height | RGB 与 Alpha 逐像素对比 | 通过 |
| 新 URP 配置/视觉几何/VFX 接线 | 静态源代码断言 | 通过；C# 未编译 |
| 保留旧 FPS 核心与大厅逻辑 | 代码与 JSON 字节对比 | 通过，部分相机及枪击 VFX 代码有所更改 |
| 大厅 HTTP 接口 | `npm test` | 通过（1 个集成测试） |
| Unity 脚本编译、URP RendererFeature | Unity Editor | **未执行** |
| 新旧游戏同场景截图/画质对比 | Unity Editor + 旧网页 | **未执行** |
| GLB/材质/粒子系统实际显示 | Unity Play Mode | **未执行** |
| Android 构建/真机画质/60 FPS/温度 | Android SDK + ADB + 目标机型 | **未执行，未生成 APK** |
| NGO 双设备/8 人联机及断线重连 | 独立设备与网络扰动 | **未执行** |

所有通过项属于资源或服务自动化检查，不能替代真实画面和用户验收。
